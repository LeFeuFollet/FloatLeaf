#import <Cocoa/Cocoa.h>
#import <WebKit/WebKit.h>

typedef void (*FLReaderCallback)(void *context, const char *json);
extern void FLRegisterFontScheme(WKWebViewConfiguration *configuration);

@interface FLReaderWebView : WKWebView <WKScriptMessageHandler, WKNavigationDelegate>
@property(nonatomic) FLReaderCallback callback;
@property(nonatomic) void *callbackContext;
@property(nonatomic, strong) NSURL *readerURL;
@end

@implementation FLReaderWebView

- (void)sendEvent:(NSDictionary *)event {
    if (!self.callback) return;
    NSData *data = [NSJSONSerialization dataWithJSONObject:event options:0 error:NULL];
    NSString *json = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    self.callback(self.callbackContext, json.UTF8String);
}

- (void)userContentController:(WKUserContentController *)controller didReceiveScriptMessage:(WKScriptMessage *)message {
    if (!message.frameInfo.mainFrame) return;
    NSDictionary *event = message.body;
    if ([event[@"kind"] isEqualToString:@"copy"]) {
        NSPasteboard *pasteboard = NSPasteboard.generalPasteboard;
        [pasteboard clearContents];
        [pasteboard setString:event[@"text"] forType:NSPasteboardTypeString];
    } else {
        [self sendEvent:event];
    }
}

- (void)webView:(WKWebView *)webView decidePolicyForNavigationAction:(WKNavigationAction *)action
 decisionHandler:(void (^)(WKNavigationActionPolicy))decide {
    // Book text arrives as data; the only document the view opens is our local renderer.
    decide([action.request.URL isEqual:self.readerURL] ? WKNavigationActionPolicyAllow : WKNavigationActionPolicyCancel);
}

- (NSArray<NSURL *> *)booksFromDrag:(id<NSDraggingInfo>)sender {
    NSArray<NSURL *> *files = [sender.draggingPasteboard readObjectsForClasses:@[NSURL.class]
        options:@{NSPasteboardURLReadingFileURLsOnlyKey: @YES}];
    NSMutableArray<NSURL *> *books = [NSMutableArray array];
    for (NSURL *file in files) {
        if ([file.pathExtension.lowercaseString isEqualToString:@"epub"]) [books addObject:file];
    }
    return books;
}

- (NSDragOperation)draggingEntered:(id<NSDraggingInfo>)sender {
    if ([self booksFromDrag:sender].count) return NSDragOperationCopy;
    return [super draggingEntered:sender];
}

- (NSDragOperation)draggingUpdated:(id<NSDraggingInfo>)sender {
    if ([self booksFromDrag:sender].count) return NSDragOperationCopy;
    return [super draggingUpdated:sender];
}

- (BOOL)prepareForDragOperation:(id<NSDraggingInfo>)sender {
    return [self booksFromDrag:sender].count || [super prepareForDragOperation:sender];
}

- (BOOL)performDragOperation:(id<NSDraggingInfo>)sender {
    NSArray<NSURL *> *books = [self booksFromDrag:sender];
    if (!books.count) return [super performDragOperation:sender];
    for (NSURL *book in books) [self sendEvent:@{@"kind": @"bookDropped", @"path": book.path}];
    return YES;
}
@end

void *FLReaderCreate(const char *resourcesDir, void *context, FLReaderCallback receive) {
    NSURL *resources = [NSURL fileURLWithPath:[NSString stringWithUTF8String:resourcesDir] isDirectory:YES];
    WKWebViewConfiguration *configuration = [[WKWebViewConfiguration alloc] init];
    FLRegisterFontScheme(configuration);
    FLReaderWebView *reader = [[FLReaderWebView alloc] initWithFrame:NSMakeRect(0, 0, 1, 1) configuration:configuration];
    reader.callback = receive;
    reader.callbackContext = context;
    reader.readerURL = [resources URLByAppendingPathComponent:@"reader.html"];
    reader.navigationDelegate = reader;
    [reader setValue:@NO forKey:@"drawsBackground"];
    [reader.configuration.userContentController addScriptMessageHandler:reader name:@"floatLeaf"];
    [reader registerForDraggedTypes:@[NSPasteboardTypeFileURL]];
    [reader loadFileURL:reader.readerURL allowingReadAccessToURL:resources];
    return (__bridge_retained void *)reader;
}

void FLReaderRun(void *view, const char *json) {
    FLReaderWebView *reader = (__bridge FLReaderWebView *)view;
    NSData *data = [[NSString stringWithUTF8String:json] dataUsingEncoding:NSUTF8StringEncoding];
    NSDictionary *command = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
    [reader callAsyncJavaScript:@"window.reader.receive(command);" arguments:@{@"command": command}
                        inFrame:nil inContentWorld:WKContentWorld.pageWorld completionHandler:nil];
}

void FLReaderDestroy(void *view) {
    FLReaderWebView *reader = (__bridge_transfer FLReaderWebView *)view;
    reader.callback = NULL;
    reader.navigationDelegate = nil;
    [reader.configuration.userContentController removeScriptMessageHandlerForName:@"floatLeaf"];
    [reader stopLoading];
    [reader removeFromSuperview];
}
