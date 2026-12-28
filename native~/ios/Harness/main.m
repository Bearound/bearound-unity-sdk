// Proves the bridge is reachable from Objective-C through a locally declared interface,
// the way the Unity native layer reaches it (not through the generated Swift header).
#import <UIKit/UIKit.h>

@interface BearoundUnityBridge : NSObject
+ (instancetype)shared;
- (void)invokeWithSessionId:(NSString *)sessionId
                  requestId:(NSString *)requestId
                     action:(NSString *)action
                   argsJson:(NSString *)argsJson;
- (void)setSinkWithSessionId:(nullable NSString *)sessionId
                     handler:(nullable void (^)(NSString *sessionId, NSString *kind,
                                                NSString *requestId, NSString *name,
                                                NSString *json))handler;
+ (void)bootstrapWithLaunchOptions:(nullable NSDictionary *)launchOptions;
+ (BOOL)handleBackgroundSession:(NSString *)identifier completion:(void (^)(void))completion;
+ (void)logLaunchStep:(NSString *)step;
@end

static void RunHarness(void) {
  BearoundUnityBridge *bridge = [BearoundUnityBridge shared];
  [bridge setSinkWithSessionId:@"s1"
                       handler:^(NSString *session, NSString *kind, NSString *requestId,
                                 NSString *name, NSString *json) {
    NSLog(@"[BearoundHarness] msg session=%@ kind=%@ requestId=%@ name=%@ json=%@ thread=%@",
          session, kind, requestId, name, json, [NSThread isMainThread] ? @"main" : @"other");
  }];
  [bridge invokeWithSessionId:@"s1" requestId:@"r1" action:@"handshake" argsJson:@"{\"protocolVersion\":1}"];
  [bridge invokeWithSessionId:@"s1" requestId:@"r2" action:@"configure" argsJson:@"{\"businessToken\":\"unity-bridge-smoke\"}"];
  if (!getenv("HARNESS_SKIP_SCAN")) {
    [bridge invokeWithSessionId:@"s1" requestId:@"r3" action:@"startScanning" argsJson:@"{}"];
  }
  [bridge invokeWithSessionId:@"s1" requestId:@"r4" action:@"isScanning" argsJson:@"{}"];
  [bridge invokeWithSessionId:@"s1" requestId:@"r5" action:@"nope" argsJson:@"{}"];
  [bridge invokeWithSessionId:@"s1" requestId:@"r6" action:@"configure" argsJson:@"{}"];
  [bridge invokeWithSessionId:@"stale" requestId:@"r7" action:@"isScanning" argsJson:@"{}"];
  // The permission actions run 2 s after launch. HARNESS_SKIP_SCAN=1 (as SIMCTL_CHILD_HARNESS_SKIP_SCAN
  // on the host) leaves startScanning out, so any location alert comes from requestForegroundPermissions.
  dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
    if (getenv("HARNESS_STALE_PERMISSION")) {
      // Only a request from a session that is not the connected one: it must neither raise a
      // location request nor get a response.
      [bridge invokeWithSessionId:@"stale" requestId:@"r12" action:@"requestForegroundPermissions" argsJson:@"{}"];
      return;
    }
    [bridge invokeWithSessionId:@"s1" requestId:@"r8" action:@"checkPermissions" argsJson:@"{}"];
    [bridge invokeWithSessionId:@"s1" requestId:@"r9" action:@"requestForegroundPermissions" argsJson:@"{}"];
    // A second request while the first waits must share it, and other actions must keep answering.
    [bridge invokeWithSessionId:@"s1" requestId:@"r10" action:@"requestForegroundPermissions" argsJson:@"{}"];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 4 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
      [bridge invokeWithSessionId:@"s1" requestId:@"r11" action:@"isScanning" argsJson:@"{}"];
    });
  });
}

@interface HarnessAppDelegate : UIResponder <UIApplicationDelegate>
@end

// The iOS 27 SDK requires the scene life cycle; the window is created here.
@interface HarnessSceneDelegate : UIResponder <UIWindowSceneDelegate>
@property (nonatomic, strong) UIWindow *window;
@end

@implementation HarnessSceneDelegate
- (void)scene:(UIScene *)scene willConnectToSession:(UISceneSession *)session options:(UISceneConnectionOptions *)options {
  self.window = [[UIWindow alloc] initWithWindowScene:(UIWindowScene *)scene];
  self.window.rootViewController = [UIViewController new];
  [self.window makeKeyAndVisible];
}
@end

@implementation HarnessAppDelegate

#if LATE_BOOTSTRAP
// The bootstrap runs from the launch notification instead of willFinishLaunching.
+ (void)load {
  [[NSNotificationCenter defaultCenter]
      addObserverForName:UIApplicationDidFinishLaunchingNotification
                  object:nil
                   queue:nil
              usingBlock:^(NSNotification *note) {
    [BearoundUnityBridge logLaunchStep:@"did_finish_launching_notification"];
    [BearoundUnityBridge bootstrapWithLaunchOptions:note.userInfo];
  }];
}
#endif

- (BOOL)application:(UIApplication *)application willFinishLaunchingWithOptions:(NSDictionary *)launchOptions {
  [BearoundUnityBridge logLaunchStep:@"will_finish_launching"];
#if !LATE_BOOTSTRAP
  [BearoundUnityBridge bootstrapWithLaunchOptions:launchOptions];
#endif
  return YES;
}

- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)launchOptions {
  [BearoundUnityBridge logLaunchStep:@"did_finish_launching"];
  RunHarness();
  return YES;
}

@end

int main(int argc, char *argv[]) {
  @autoreleasepool {
    return UIApplicationMain(argc, argv, nil, NSStringFromClass([HarnessAppDelegate class]));
  }
}
