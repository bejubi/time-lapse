// -------------------------------------------------------------------------
// Entry point / demo
// -------------------------------------------------------------------------
namespace TimeLapse.Console;

internal class Program
{
    static void Main(string[] args)
    {
        var creator = new TimeLapseCreator(); // assumes "ffmpeg" is on PATH
        // Custom path example: new TimeLapseCreator(@"C:\ffmpeg\bin\ffmpeg.exe");

        // --- Example 1: Simple uniform frame rate ---
        var result = creator.Create(
            inputFolder: @"C:\Photos\TimeLapse",
            outputFile: @"C:\Output\timelapse.mp4",
            frameRate: 30,       // 30 fps output
            quality: 18,         // 18 = high quality (18–28 is typical range)
            resolution: new TimeLapseCreator.Resolution { X = 1920, Y = 1080 } // null to keep original resolution
        );

        System.Console.WriteLine(result);

        // --- Example 2: Concat method (handles irregular filenames) ---
        var result2 = creator.CreateWithConcat(
            inputFolder: @"C:\Photos\TimeLapse",
            outputFile: @"C:\Output\timelapse_concat.mp4",
            secondsPerFrame: 1.0 / 24,  // 24 fps
            resolution: null
        );

        System.Console.WriteLine(result2);
    }
}