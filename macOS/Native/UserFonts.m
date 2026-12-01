#import <WebKit/WebKit.h>

@interface FLUserFonts : NSObject <WKURLSchemeHandler>
@end

@implementation FLUserFonts
- (void)webView:(WKWebView *)view startURLSchemeTask:(id<WKURLSchemeTask>)task {
    NSURL *url = task.request.URL;
    NSString *key = url.lastPathComponent;
    NSCharacterSet *hex = [NSCharacterSet characterSetWithCharactersInString:@"0123456789abcdef"];
    if ([url.host isEqual:@"library"] && key.length == 64 &&
        [key rangeOfCharacterFromSet:hex.invertedSet].location == NSNotFound) {
        NSFileManager *files = NSFileManager.defaultManager;
        NSURL *support = [files URLsForDirectory:NSApplicationSupportDirectory inDomains:NSUserDomainMask].firstObject;
        NSURL *fonts = [support URLByAppendingPathComponent:@"FloatLeaf/Fonts" isDirectory:YES];
        NSURL *folder = [fonts URLByAppendingPathComponent:key isDirectory:YES];
        NSURL *font = [files contentsOfDirectoryAtURL:folder includingPropertiesForKeys:nil
                                              options:NSDirectoryEnumerationSkipsHiddenFiles error:nil].firstObject;
        if (font) {
            NSData *bytes = [NSData dataWithContentsOfURL:font options:NSDataReadingMappedIfSafe error:nil];
            if (bytes) {
                NSDictionary *headers = @{@"Content-Type": @"application/octet-stream", @"Access-Control-Allow-Origin": @"*"};
                [task didReceiveResponse:[[NSHTTPURLResponse alloc] initWithURL:url statusCode:200
                                 HTTPVersion:@"HTTP/1.1" headerFields:headers]];
                [task didReceiveData:bytes];
                [task didFinish];
                return;
            }
        }
    }
    [task didFailWithError:[NSError errorWithDomain:NSURLErrorDomain code:NSURLErrorFileDoesNotExist userInfo:nil]];
}
- (void)webView:(WKWebView *)view stopURLSchemeTask:(id<WKURLSchemeTask>)task {}
@end

void FLRegisterFontScheme(WKWebViewConfiguration *configuration) {
    [configuration setURLSchemeHandler:[FLUserFonts new] forURLScheme:@"floatleaf-font"];
}
