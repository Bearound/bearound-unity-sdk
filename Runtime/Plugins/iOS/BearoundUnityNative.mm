// Native layer of the BeAround Unity package. Compiled into UnityFramework.
// It exposes the C transport described in Documentation~/protocol.md and installs the launch hook
// that starts the native SDK before the Unity engine exists.
//
// Unity compiles this file with Objective-C exceptions disabled, so there are no @try blocks here.
// The bridge never throws into the caller (protocol rule 9).

#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>

#include "AppDelegateListener.h"

NS_ASSUME_NONNULL_BEGIN

// Provided at link time by BearoundUnityBridge.framework.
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

NS_ASSUME_NONNULL_END

typedef void (*BearoundUnitySinkCallback)(const char *sessionId, const char *kind,
                                          const char *requestId, const char *name,
                                          const char *json);

static NSString *BearoundString(const char *value)
{
    if (value == NULL) return @"";
    NSString *string = [NSString stringWithUTF8String:value];
    return string != nil ? string : @"";
}

extern "C" void bearound_unity_invoke(const char *sessionId, const char *requestId,
                                      const char *action, const char *argsJson)
{
    [[BearoundUnityBridge shared] invokeWithSessionId:BearoundString(sessionId)
                                            requestId:BearoundString(requestId)
                                               action:BearoundString(action)
                                             argsJson:BearoundString(argsJson)];
}

extern "C" void bearound_unity_set_sink(const char *sessionId, BearoundUnitySinkCallback callback)
{
    if (callback == NULL) {
        [[BearoundUnityBridge shared] setSinkWithSessionId:nil handler:nil];
        return;
    }
    void (^handler)(NSString *, NSString *, NSString *, NSString *, NSString *) =
        ^(NSString *session, NSString *kind, NSString *requestId, NSString *name, NSString *json) {
            // The C strings are only valid during the call; the receiver copies them.
            callback(session.UTF8String, kind.UTF8String, requestId.UTF8String,
                     name.UTF8String, json.UTF8String);
        };
#if !__has_feature(objc_arc)
    handler = [[handler copy] autorelease];
#endif
    [[BearoundUnityBridge shared] setSinkWithSessionId:BearoundString(sessionId) handler:handler];
}

@interface BearoundUnityLaunchHook : NSObject <AppDelegateListener>
@end

static BearoundUnityLaunchHook *gBearoundUnityLaunchHook = nil;

@implementation BearoundUnityLaunchHook {
    BOOL _bootstrapped;
}

+ (void)load
{
    [BearoundUnityBridge logLaunchStep:@"native_layer_loaded"];
    gBearoundUnityLaunchHook = [[BearoundUnityLaunchHook alloc] init];
    UnityRegisterAppDelegateListener(gBearoundUnityLaunchHook);
    [[NSNotificationCenter defaultCenter] addObserver:gBearoundUnityLaunchHook
                                             selector:@selector(bearoundDidFinishLaunching:)
                                                 name:UIApplicationDidFinishLaunchingNotification
                                               object:nil];
}

// Posted synchronously from application:willFinishLaunchingWithOptions:. The notification's
// userInfo is the launch options dictionary itself (nil when the launch has no options).
- (void)applicationWillFinishLaunchingWithOptions:(NSNotification *)notification
{
    [BearoundUnityBridge logLaunchStep:@"will_finish_launching"];
    [BearoundUnityBridge bootstrapWithLaunchOptions:notification.userInfo];
    _bootstrapped = YES;
}

- (void)bearoundDidFinishLaunching:(NSNotification *)notification
{
    [BearoundUnityBridge logLaunchStep:[NSString stringWithFormat:@"did_finish_launching bootstrapped=%@",
                                        _bootstrapped ? @"YES" : @"NO"]];
}

// userInfo is @{ identifier: completionHandler }. When the bridge does not own the session the
// handler stays untouched for the other listeners.
- (void)onHandleEventsForBackgroundURLSession:(NSNotification *)notification
{
    [notification.userInfo enumerateKeysAndObjectsUsingBlock:^(id key, id handler, BOOL *stop) {
        if (![key isKindOfClass:[NSString class]] || handler == nil) return;
        [BearoundUnityBridge handleBackgroundSession:(NSString *)key completion:(void (^)(void))handler];
    }];
}

@end
