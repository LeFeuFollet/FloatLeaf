#import <AppKit/AppKit.h>
#import <WebKit/WebKit.h>

extern void *FLReaderCreate(const char *resources, void *context, void (*receive)(void *, const char *));
extern void FLReaderRun(void *view, const char *json);
extern void FLReaderDestroy(void *view);
extern void fl_conceal_window(void *window, int concealed);
extern int fl_pointer_in_window(void *window);

static __weak WKWebView *testWeb;
static NSString *lastCommand;

static void PrintLayout(void) {
    NSString *script =
        @"(() => { const v=document.querySelector('#viewport'), f=document.querySelector('#flow'), ps=document.querySelectorAll('p[data-index]');"
         "const box = r => [r.x,r.y,r.width,r.height];"
         "const glyph = i => { const w=document.createTreeWalker(ps[i],NodeFilter.SHOW_TEXT); let n;"
         "while((n=w.nextNode())&&!n.length){} if(!n) return null; const r=new Range();"
         "r.setStart(n,Math.min(i===20?3:0,n.length-1));r.setEnd(n,r.startOffset+1);return box(r.getBoundingClientRect());};"
         "const measure=() => {const s=getComputedStyle(f);return { viewport:box(v.getBoundingClientRect()),"
         "scroll:[v.scrollLeft,v.scrollTop,v.scrollWidth,v.scrollHeight],flow:box(f.getBoundingClientRect()),"
         "inlineHeight:f.style.height,height:s.height,width:s.width,columns:s.columnCount,columnWidth:s.columnWidth,gap:s.columnGap,"
         "transform:s.transform,first:ps.length&&glyph(0),middle:ps.length>20&&glyph(20),last:ps.length&&glyph(ps.length-1)};};"
         "const base=measure(); f.style.height=v.clientHeight+'px';const exact=measure();"
         "f.style.columnCount='auto';f.style.columnWidth=v.clientWidth+'px';const columnWidth=measure();"
         "document.querySelector('#paragraphs').style.display='contents';"
         "return {viewport:[innerWidth,innerHeight],ua:navigator.userAgent,paged:document.documentElement.className,"
         "base,explicitHeight:exact,explicitWidth:columnWidth,flatParagraphs:measure()}; })()";
    __block BOOL done = NO;
    [testWeb evaluateJavaScript:script completionHandler:^(id layout, NSError *error) {
        fprintf(stderr, "WebKit geometry: %s\n", (error.localizedDescription ?: [layout description]).UTF8String);
        done = YES;
    }];
    NSDate *until = [NSDate dateWithTimeIntervalSinceNow:2];
    while (!done && until.timeIntervalSinceNow > 0)
        [NSRunLoop.currentRunLoop runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.02]];
}

static void Require(BOOL ok, NSString *message) {
    if (ok) return;
    fprintf(stderr, "%s\n", message.UTF8String);
    exit(EXIT_FAILURE);
}

static void WaitUntil(BOOL (^predicate)(void), NSString *check) {
    NSDate *deadline = [NSDate dateWithTimeIntervalSinceNow:15];
    while (!predicate()) {
        if (deadline.timeIntervalSinceNow <= 0) {
            PrintLayout();
            Require(NO, [NSString stringWithFormat:@"Timed out waiting for %@ after %@", check, lastCommand]);
        }
        NSEvent *event = [NSApp nextEventMatchingMask:NSEventMaskAny
            untilDate:[NSDate dateWithTimeIntervalSinceNow:0.025] inMode:NSDefaultRunLoopMode dequeue:YES];
        if (event) [NSApp sendEvent:event];
        [NSApp updateWindows];
    }
}

static void Receive(void *context, const char *json) {
    fprintf(stderr, "WebKit event %s\n", json);
    NSMutableArray *events = (__bridge NSMutableArray *)context;
    NSData *data = [[NSString stringWithUTF8String:json] dataUsingEncoding:NSUTF8StringEncoding];
    NSDictionary *message = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
    if (message) [events addObject:message];
}

static NSDictionary *WaitFor(NSMutableArray *events, NSString *kind, BOOL (^matches)(NSDictionary *)) {
    __block NSDictionary *found = nil;
    WaitUntil(^BOOL{
        for (NSDictionary *event in events) {
            if ([event[@"kind"] isEqual:kind] && (!matches || matches(event))) {
                found = event;
                return YES;
            }
        }
        return NO;
    }, kind);
    [events removeObjectIdenticalTo:found];
    return found;
}

static void Send(void *view, NSDictionary *command) {
    lastCommand = [NSString stringWithFormat:@"%@ revision %@ paragraph %@ offset %@ atEnd %@",
                   command[@"kind"], command[@"revision"], command[@"paragraph"], command[@"offset"], command[@"atEnd"]];
    fprintf(stderr, "Sending %s\n", lastCommand.UTF8String);
    NSData *data = [NSJSONSerialization dataWithJSONObject:command options:0 error:NULL];
    NSString *json = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    FLReaderRun(view, json.UTF8String);
}

static id Evaluate(WKWebView *web, NSString *script) {
    __block BOOL complete = NO;
    __block id output = nil;
    [web evaluateJavaScript:script completionHandler:^(id value, NSError *error) {
        Require(!error, error.localizedDescription);
        output = value;
        complete = YES;
    }];
    WaitUntil(^BOOL{ return complete; }, @"WebKit evaluation");
    return output;
}

int main(int argc, const char *argv[]) {
    @autoreleasepool {
        Require(argc == 2, @"Usage: ReaderSmoke /absolute/path/to/reader/resources");
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyAccessory];
        [NSApp finishLaunching];
        NSWindow *window = [[NSWindow alloc] initWithContentRect:NSMakeRect(40, 40, 470, 300)
            styleMask:NSWindowStyleMaskTitled backing:NSBackingStoreBuffered defer:NO];
        window.releasedWhenClosed = NO;
        NSMutableArray *events = [NSMutableArray array];
        void *view = FLReaderCreate(argv[1], (__bridge void *)events, Receive);
        Require(view != NULL, @"Could not create reader");
        WKWebView *web = (__bridge WKWebView *)view;
        testWeb = web;
        window.contentView = web;
        [window makeKeyAndOrderFront:nil];
        WaitFor(events, @"ready", nil);

        Send(view, @{@"kind": @"style", @"style": @{
            @"paper": @"#152820", @"ink": @"#dae2db", @"paperOpacity": @0.22, @"textOpacity": @0.72,
            @"chineseFont": @"Songti SC", @"englishFont": @"Georgia", @"fontSize": @19,
            @"paged": @YES, @"english": @NO }});
        NSMutableArray *paragraphs = [NSMutableArray arrayWithObject:@{
            @"text": @"🌿甲①乙，正文。", @"notes": @[@{ @"start": @3, @"length": @1, @"text": @"第一条脚注" }] }];
        for (int i = 1; i <= 34; i++) {
            NSString *line = [NSString stringWithFormat:@"第 %d 段。这一段用于分页，让每行的文字有实际的换行位置。", i];
            [paragraphs addObject:@{@"text": line, @"notes": @[]}];
        }
        Send(view, @{@"kind": @"show", @"revision": @1, @"bookTitle": @"浮页", @"chapterTitle": @"第一章",
            @"paragraphs": paragraphs, @"paragraph": @20, @"offset": @3});
        NSDictionary *middle = WaitFor(events, @"position", ^BOOL(NSDictionary *event) {
            return [event[@"paragraph"] intValue] == 20 && [event[@"offset"] intValue] == 3;
        });
        NSDictionary *geometry = Evaluate(web,
            @"(() => { const v = document.querySelector('#viewport'), f = document.querySelector('#flow');"
             "const target = document.querySelector('[data-index=\"20\"]'), r = document.createRange();"
             "r.setStart(target.firstChild, 3); r.setEnd(target.firstChild, 4);"
             "const c = r.getBoundingClientRect(), b = v.getBoundingClientRect(), s = getComputedStyle(f);"
             "return {paged:document.documentElement.classList.contains('paged'), viewport:[b.x,b.y,b.width,b.height],"
             "flow:[f.scrollWidth,f.scrollHeight,s.columnCount,s.columnGap], scroll:[v.scrollLeft,v.scrollTop,v.scrollWidth,v.scrollHeight],"
             "glyph:[c.x,c.y,c.width,c.height], visible:c.width>0 && c.right>b.left && c.left<b.right && c.bottom>b.top && c.top<b.bottom}; })()");
        Require([middle[@"page"] intValue] > 1 && [middle[@"pages"] intValue] > 2 && [geometry[@"visible"] boolValue],
                [NSString stringWithFormat:@"Saved passage is off-page: %@; WK layout: %@", middle, geometry]);
        Send(view, @{@"kind": @"go", @"revision": @1, @"paragraph": @0, @"offset": @2, @"highlight": @"甲①乙"});
        WaitFor(events, @"position", ^BOOL(NSDictionary *event) {
            return [event[@"page"] intValue] == 1 && [event[@"offset"] intValue] == 2;
        });
        NSString *marked = Evaluate(web, @"Array.from(document.querySelectorAll('mark'), m => m.textContent).join('')");
        Require([marked isEqual:@"甲①乙"], @"Highlight must span the footnote without changing its UTF-16 position");
        NSNumber *noteOpened = Evaluate(web,
            @"document.querySelector('sup').click(); !document.querySelector('#note').hidden && document.querySelector('#note-text').textContent === '第一条脚注'");
        Require(noteOpened.boolValue, @"Clicking the superscript must open its note");
        Send(view, @{@"kind": @"go", @"revision": @1, @"paragraph": @0, @"offset": @0});
        WaitFor(events, @"position", ^BOOL(NSDictionary *event) {
            return [event[@"page"] intValue] == 1 && [event[@"offset"] intValue] == 0;
        });

        Evaluate(web,
            @"(() => { const p = document.querySelector('#paragraphs p');"
             "p.dispatchEvent(new PointerEvent('pointerdown', {bubbles:true,button:0,clientX:25,clientY:70}));"
             "const r = document.createRange(); r.setStart(p.firstChild,2); r.setEnd(p.lastChild,1);"
             "getSelection().removeAllRanges(); getSelection().addRange(r);"
             "p.dispatchEvent(new PointerEvent('pointerup', {bubbles:true,button:0,clientX:80,clientY:70}));"
             "return true; })()");
        WaitUntil(^BOOL{ return [Evaluate(web, @"!document.querySelector('#selection-menu').hidden") boolValue]; },
            @"selection menu");
        Evaluate(web, @"document.querySelector('#excerpt').click(); true");
        NSDictionary *excerpt = WaitFor(events, @"excerpt", nil);
        Require([excerpt[@"text"] isEqual:@"甲①乙"] && [excerpt[@"offset"] intValue] == 2 &&
            [excerpt[@"paragraph"] intValue] == 0, @"Excerpt text and location must survive the native bridge");

        Evaluate(web, @"document.querySelector('#viewport').dispatchEvent(new WheelEvent('wheel',{deltaY:100,bubbles:true,cancelable:true})); true");
        WaitFor(events, @"position", ^BOOL(NSDictionary *event) { return [event[@"page"] intValue] == 2; });
        Send(view, @{@"kind": @"go", @"revision": @1, @"paragraph": @0, @"offset": @0, @"atEnd": @YES});
        WaitFor(events, @"position", ^BOOL(NSDictionary *event) {
            return [event[@"page"] intValue] == [event[@"pages"] intValue];
        });
        Evaluate(web, @"document.body.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true})); true");
        NSDictionary *boundary = WaitFor(events, @"boundary", nil);
        Require([boundary[@"direction"] intValue] == 1, @"Turning past the last page must request the next chapter");
        Send(view, @{@"kind": @"show", @"revision": @2, @"bookTitle": @"浮页", @"chapterTitle": @"第二章",
            @"paragraphs": @[@{@"text": @"新章正文", @"notes": @[]}], @"paragraph": @0, @"offset": @0});
        WaitFor(events, @"position", ^BOOL(NSDictionary *event) { return [event[@"revision"] intValue] == 2; });
        Require([Evaluate(web, @"document.querySelector('#chapter-title').textContent") isEqual:@"第二章"], @"Next chapter");

        void *windowHandle = (__bridge void *)window;
        NSRect original = window.frame;
        fl_conceal_window(windowHandle, 1);
        Require(window.ignoresMouseEvents && window.alphaValue == 0 && NSEqualRects(original, window.frame),
            @"A concealed reader must pass clicks through and retain its bounds");
        Require((fl_pointer_in_window(windowHandle) != 0) == NSPointInRect(NSEvent.mouseLocation, original),
            @"Hidden window hover must still use its original screen coordinates");
        fl_conceal_window(windowHandle, 0);
        Require(!window.ignoresMouseEvents && window.alphaValue == 1, @"The revealed reader must accept input");
        [web removeFromSuperview];
        FLReaderDestroy(view);
        [window close];
        puts("AppKit / WebKit reader and hover bridge passed.");
        return 0;
    }
}
