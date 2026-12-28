// Development helper for the proof app. It is not part of the package.
#import <Foundation/Foundation.h>
#import <CoreLocation/CoreLocation.h>
#import <BackgroundTasks/BackgroundTasks.h>

#import <UIKit/UIKit.h>
#include <sys/stat.h>
#include <fcntl.h>
#include <unistd.h>
#include <stdio.h>

static CLLocationManager *proofLocationManager = nil;
static dispatch_queue_t proofMarksQueue = nil;
static NSDateFormatter *proofMarksFormatter = nil;
static NSString *proofMarksPath = nil;
static int64_t proofProcessStartMs, proofFirstForegroundMs;
static BOOL proofBackgroundLaunch;

static int64_t ProofNowMs(void) {
    return (int64_t)(NSDate.date.timeIntervalSince1970 * 1000);
}

// Appends one line to Documents/proof-marks.log. Safe from any thread; the file is opened, appended and closed per line.
static void ProofWriteMark(NSString *text) {
    if (proofMarksQueue == nil) return;
    NSString *now = [proofMarksFormatter stringFromDate:[NSDate date]];
    NSString *line = [NSString stringWithFormat:@"%@ pid=%d %@\n", now, (int)getpid(), text ?: @""];
    dispatch_async(proofMarksQueue, ^{
        NSData *data = [line dataUsingEncoding:NSUTF8StringEncoding];
        NSFileHandle *handle = [NSFileHandle fileHandleForWritingAtPath:proofMarksPath];
        if (handle == nil) {
            [[NSFileManager defaultManager] createFileAtPath:proofMarksPath contents:nil attributes:nil];
            handle = [NSFileHandle fileHandleForWritingAtPath:proofMarksPath];
        }
        if (handle == nil) return;
        [handle seekToEndOfFile];
        [handle writeData:data];
        [handle synchronizeFile];
        [handle closeFile];
    });
}

static NSString *ProofAppStateText(void) {
    __block NSInteger state = -1;
    if ([NSThread isMainThread]) {
        state = (NSInteger)[UIApplication sharedApplication].applicationState;
    } else {
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        dispatch_async(dispatch_get_main_queue(), ^{
            state = (NSInteger)[UIApplication sharedApplication].applicationState;
            dispatch_semaphore_signal(done);
        });
        if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC)) != 0) {
            return @"unknown";
        }
    }
    return [NSString stringWithFormat:@"%ld", (long)state];
}

@interface ProofMarksHelper : NSObject
@end

@implementation ProofMarksHelper

static dispatch_source_t proofAliveTimer = nil;

+ (void)load {
    // A launch by the system gives stderr as a character device that is not a terminal: capture the process output in a file.
    BOOL outputRedirect = NO;
    const char *stderrMode = "other";
    struct stat st;
    BOOL isTty = isatty(2) != 0;
    if (fstat(2, &st) == 0) {
        if (S_ISCHR(st.st_mode)) stderrMode = "chr";
        else if (S_ISFIFO(st.st_mode)) stderrMode = "fifo";
        else if (S_ISSOCK(st.st_mode)) stderrMode = "sock";
        else if (S_ISREG(st.st_mode)) stderrMode = "reg";
        if (S_ISCHR(st.st_mode) && !isTty) {
            NSString *docs = [NSHomeDirectory() stringByAppendingPathComponent:@"Documents"];
            [[NSFileManager defaultManager] createDirectoryAtPath:docs withIntermediateDirectories:YES attributes:nil error:nil];
            int fd = open([[docs stringByAppendingPathComponent:@"proof-output.log"] fileSystemRepresentation], O_WRONLY | O_CREAT | O_APPEND, 0644);
            if (fd >= 0) {
                dup2(fd, 1);
                dup2(fd, 2);
                close(fd);
                setvbuf(stdout, NULL, _IOLBF, 0);
                setvbuf(stderr, NULL, _IONBF, 0);
                outputRedirect = YES;
            }
        }
    }
    NSString *documents = NSSearchPathForDirectoriesInDomains(NSDocumentDirectory, NSUserDomainMask, YES).firstObject;
    proofMarksPath = [documents stringByAppendingPathComponent:@"proof-marks.log"];
    proofMarksQueue = dispatch_queue_create("io.bearound.unity.proof.marks", DISPATCH_QUEUE_SERIAL);
    proofMarksFormatter = [[NSDateFormatter alloc] init];
    proofMarksFormatter.locale = [NSLocale localeWithLocaleIdentifier:@"en_US_POSIX"];
    proofMarksFormatter.timeZone = [NSTimeZone timeZoneForSecondsFromGMT:0];
    proofMarksFormatter.dateFormat = @"yyyy-MM-dd'T'HH:mm:ss.SSS'Z'";

    proofProcessStartMs = ProofNowMs();
    ProofWriteMark(@"process_start");
    ProofWriteMark([NSString stringWithFormat:@"output_redirect=%@ stderrMode=%s tty=%@", outputRedirect ? @"YES" : @"NO", stderrMode, isTty ? @"YES" : @"NO"]);

    NSNotificationCenter *center = [NSNotificationCenter defaultCenter];
    NSOperationQueue *mainQueue = [NSOperationQueue mainQueue];

    [center addObserverForName:UIApplicationDidFinishLaunchingNotification object:nil queue:mainQueue usingBlock:^(NSNotification *note) {
        // UIApplication also starts normal launches in the background. Require a prior
        // session and a separate background execution interval before the first UI.
        if ([[NSUserDefaults standardUserDefaults] boolForKey:@"proof.hadForeground"]) {
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 3 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
                if (!proofFirstForegroundMs && UIApplication.sharedApplication.applicationState == UIApplicationStateBackground) {
                    proofBackgroundLaunch = YES;
                    ProofWriteMark(@"native_background_launch_confirmed");
                }
            });
        }
        NSDictionary *info = note.userInfo;
        NSString *keys = @"none";
        if (info.count > 0) {
            keys = [[info.allKeys sortedArrayUsingSelector:@selector(compare:)] componentsJoinedByString:@","];
        }
        BOOL location = info[UIApplicationLaunchOptionsLocationKey] != nil;
        ProofWriteMark([NSString stringWithFormat:@"did_finish_launching appState=%ld options=%@ location=%@",
                        (long)[UIApplication sharedApplication].applicationState, keys, location ? @"YES" : @"NO"]);
    }];

    NSDictionary<NSNotificationName, NSString *> *simple = @{
        UIApplicationDidBecomeActiveNotification: @"did_become_active",
        UIApplicationWillResignActiveNotification: @"will_resign_active",
        UIApplicationDidEnterBackgroundNotification: @"did_enter_background",
        UIApplicationWillEnterForegroundNotification: @"will_enter_foreground",
        UIApplicationWillTerminateNotification: @"will_terminate",
    };
    for (NSNotificationName name in simple) {
        NSString *mark = simple[name];
        [center addObserverForName:name object:nil queue:mainQueue usingBlock:^(NSNotification *note) {
            if (!proofFirstForegroundMs && ([name isEqualToString:UIApplicationWillEnterForegroundNotification] ||
                                           [name isEqualToString:UIApplicationDidBecomeActiveNotification])) {
                proofFirstForegroundMs = ProofNowMs();
                [[NSUserDefaults standardUserDefaults] setBool:YES forKey:@"proof.hadForeground"];
            }
            ProofWriteMark(mark);
            dispatch_sync(proofMarksQueue, ^{});
        }];
    }

    dispatch_queue_t timerQueue = dispatch_queue_create("io.bearound.unity.proof.alive", DISPATCH_QUEUE_SERIAL);
    proofAliveTimer = dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER, 0, 0, timerQueue);
    dispatch_source_set_timer(proofAliveTimer, dispatch_time(DISPATCH_TIME_NOW, 15 * NSEC_PER_SEC), 15 * NSEC_PER_SEC, NSEC_PER_SEC);
    dispatch_source_set_event_handler(proofAliveTimer, ^{
        ProofWriteMark([NSString stringWithFormat:@"alive appState=%@", ProofAppStateText()]);
    });
    dispatch_resume(proofAliveTimer);
}

@end

extern "C" {

int64_t proof_wake_start_ms(void) { return proofBackgroundLaunch ? proofProcessStartMs : 0; }
int64_t proof_wake_end_ms(void) { return proofBackgroundLaunch ? proofFirstForegroundMs : 0; }

void proof_mark(const char *text) {
    ProofWriteMark(text != NULL ? [NSString stringWithUTF8String:text] : @"");
}

void proof_request_always_location(void) {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (proofLocationManager == nil) {
            proofLocationManager = [[CLLocationManager alloc] init];
        }
        [proofLocationManager requestAlwaysAuthorization];
        NSLog(@"[BearoundProof] always_request sent");
    });
}

int proof_location_status(void) {
    if (proofLocationManager != nil) {
        return (int)proofLocationManager.authorizationStatus;
    }
    return (int)[[CLLocationManager alloc] init].authorizationStatus;
}

void proof_simulate_bg_task(const char *identifier) {
    NSString *taskId = identifier != NULL ? [NSString stringWithUTF8String:identifier] : @"";
    dispatch_async(dispatch_get_main_queue(), ^{
        BGTaskScheduler *scheduler = [BGTaskScheduler sharedScheduler];
        SEL selector = NSSelectorFromString(@"_simulateLaunchForTaskWithIdentifier:");
        BOOL responds = [scheduler respondsToSelector:selector];
        NSLog(@"[BearoundProof] bg_simulate id=%@ responds=%@", taskId, responds ? @"YES" : @"NO");
        if (responds) {
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Warc-performSelector-leaks"
            [scheduler performSelector:selector withObject:taskId];
#pragma clang diagnostic pop
        }
    });
}

}
