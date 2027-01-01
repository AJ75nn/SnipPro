#import <Foundation/Foundation.h>
#import <Vision/Vision.h>

// Keep image data in memory. No temporary screenshots or network requests.
int main(void) {
    @autoreleasepool {
        NSData *data = [[NSFileHandle fileHandleWithStandardInput] readDataToEndOfFile];
        VNImageRequestHandler *handler = [[VNImageRequestHandler alloc] initWithData:data options:@{}];
        VNRecognizeTextRequest *request = [[VNRecognizeTextRequest alloc] init];
        request.recognitionLevel = VNRequestTextRecognitionLevelAccurate;
        request.automaticallyDetectsLanguage = YES;
        NSError *error = nil;
        if (![handler performRequests:@[request] error:&error]) {
            fprintf(stderr, "%s\n", error.localizedDescription.UTF8String ?: "Vision");
            return 1;
        }
        for (VNRecognizedTextObservation *line in request.results) {
            VNRecognizedText *match = [line topCandidates:1].firstObject;
            if (match) puts(match.string.UTF8String);
        }
    }
    return 0;
}
