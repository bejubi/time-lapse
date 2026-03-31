namespace TimeLapse.Tests.Integration;

[TestClass]
public sealed class TimeLapseCreatorTest
{
    [TestMethod]
    public void CreateTest()
    {
        const string ffmpegPath = @"C:\Program Files\ffmpeg\bin\ffmpeg.exe";
        var creator = new TimeLapseCreator(ffmpegPath); // assumes "ffmpeg" is on PATH
        // Custom path example: new TimeLapseCreator(@"C:\ffmpeg\bin\ffmpeg.exe");

        // --- Example 1: Simple uniform frame rate ---
        var result = creator.Create(
            inputFolder: @"C:\Users\MarkJohnson\Downloads\GoPro",
            outputFile: @"C:\temp\timelapse.mp4",
            frameRate: 15,       // 30 fps output
            quality: 18,         // 18 = high quality (18–28 is typical range)
            resolution: "1920x1080",  // null to keep original resolution
            brightnessThreshold: 0.1F
        );

        result.DumpJsonToDebug();

        //// --- Example 2: Concat method (handles irregular filenames) ---
        //var result2 = creator.CreateWithConcat(
        //    inputFolder: @"C:\Users\MarkJohnson\Downloads\GoPro",
        //    outputFile: @"C:\Output\timelapse_concat.mp4",
        //    secondsPerFrame: 1.0 / 24,  // 24 fps
        //    resolution: null
        //);

        //System.Console.WriteLine(result2);
    }
}