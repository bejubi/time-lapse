using System.Diagnostics;

namespace TimeLapse;

/// <summary>
/// Creates a time-lapse video from a folder of JPG images using FFmpeg.
/// Install FFmpeg: https://ffmpeg.org/download.html
/// NuGet alternative: Install-Package Xabe.FFmpeg
/// </summary>
public class TimeLapseCreator(string ffmpegPath = "ffmpeg")
{
    /// <summary>
    /// Creates a time-lapse video from JPG files in the specified folder.
    /// </summary>
    /// <param name="inputFolder">Folder containing JPG images (sorted alphabetically/numerically)</param>
    /// <param name="outputFile">Output video file path (e.g., output.mp4)</param>
    /// <param name="frameRate">Frames per second in the output video (default: 24)</param>
    /// <param name="quality">CRF quality 0-51, lower = better quality (default: 23)</param>
    /// <param name="resolution">Output resolution e.g. "1920x1080", null = keep original</param>
    public TimeLapseResult Create(
        string inputFolder,
        string outputFile,
        int frameRate = 24,
        int quality = 23,
        string? resolution = null)
    {
        // Validate inputs
        if (!Directory.Exists(inputFolder))
            return TimeLapseResult.Failure($"Input folder not found: {inputFolder}");

        var jpgFiles = GetSortedJpgFiles(inputFolder);
        if (jpgFiles.Count == 0)
            return TimeLapseResult.Failure("No JPG files found in input folder.");

        Console.WriteLine($"Found {jpgFiles.Count} JPG files.");

        // Create a numbered symlink sequence in a temp folder so FFmpeg
        // can use its glob/sequence pattern (handles non-sequential filenames)
        var tempFolder = Path.Combine(Path.GetTempPath(), $"timelapse_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempFolder);

        try
        {
            // Copy/hard-link files with sequential naming: frame_000001.jpg, etc.
            PrepareSequentialFrames(jpgFiles, tempFolder);

            // Build FFmpeg arguments
            var inputPattern = Path.Combine(tempFolder, "frame_%06d.jpg");
            var args = BuildFfMpegArgs(inputPattern, outputFile, frameRate, quality, resolution);

            Console.WriteLine($"Running FFmpeg: {ffmpegPath} {args}");

            // Execute FFmpeg
            var (exitCode, stderr) = RunFfMpeg(args);

            return exitCode != 0 
                ? TimeLapseResult.Failure($"FFmpeg failed (exit {exitCode}):\n{stderr}") 
                : TimeLapseResult.Success(outputFile, jpgFiles.Count, frameRate);
        }
        finally
        {
            // Clean up temp folder
            if (Directory.Exists(tempFolder))
                Directory.Delete(tempFolder, recursive: true);
        }
    }

    /// <summary>
    /// Creates a time-lapse using a concat file (better for mixed/non-uniform filenames).
    /// Each image can have its own duration for variable-speed time-lapses.
    /// </summary>
    public TimeLapseResult CreateWithConcat(
        string inputFolder,
        string outputFile,
        double secondsPerFrame = 0.04167, // ~24fps default
        string? resolution = null)
    {
        if (!Directory.Exists(inputFolder))
            return TimeLapseResult.Failure($"Input folder not found: {inputFolder}");

        var jpgFiles = GetSortedJpgFiles(inputFolder);
        if (jpgFiles.Count == 0)
            return TimeLapseResult.Failure("No JPG files found in input folder.");

        var concatFile = Path.GetTempFileName();

        try
        {
            // Write FFmpeg concat manifest
            WriteConcatFile(concatFile, jpgFiles, secondsPerFrame);

            var scaleFilter = resolution != null
                ? $"-vf scale={resolution.Replace("x", ":")}:flags=lanczos"
                : string.Empty;

            var args = $"-y -f concat -safe 0 -i \"{concatFile}\" " +
                       $"{scaleFilter} -c:v libx264 -pix_fmt yuv420p \"{outputFile}\"";

            var (exitCode, stderr) = RunFfMpeg(args);

            return exitCode != 0 
                ? TimeLapseResult.Failure($"FFmpeg failed (exit {exitCode}):\n{stderr}") 
                : TimeLapseResult.Success(outputFile, jpgFiles.Count, (int)(1.0 / secondsPerFrame));
        }
        finally
        {
            File.Delete(concatFile);
        }
    }

    private static List<string> GetSortedJpgFiles(string folder)
    {
        return Directory
            .EnumerateFiles(folder, "*.jpg", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(folder, "*.jpeg", SearchOption.TopDirectoryOnly))
            .OrderBy(f => f, new NaturalSortComparer()) // handles frame1, frame2, ..., frame10 correctly
            .ToList();
    }

    private static void PrepareSequentialFrames(List<string> files, string tempFolder)
    {
        for (var i = 0; i < files.Count; i++)
        {
            var dest = Path.Combine(tempFolder, $"frame_{i + 1:D6}.jpg");
            // Use hard link where possible (same drive); fall back to copy
            try
            {
                File.CreateSymbolicLink(dest, files[i]);
            }
            catch
            {
                File.Copy(files[i], dest);
            }
        }
    }

    private static string BuildFfMpegArgs(string inputPattern,
        string outputFile,
        int frameRate,
        int quality,
        string? resolution)
    {
        var scaleFilter = resolution != null
            ? $"-vf \"scale={resolution.Replace("x", ":")}:flags=lanczos\""
            : string.Empty;

        // -framerate: input FPS (how fast to read images)
        // -c:v libx264: H.264 codec, widely compatible
        // -crf: quality (18=high quality, 28=smaller file)
        // -pix_fmt yuv420p: required for QuickTime/browser compatibility
        return $"-y -framerate {frameRate} -i \"{inputPattern}\" " +
               $"{scaleFilter} -c:v libx264 -crf {quality} -pix_fmt yuv420p \"{outputFile}\"";
    }

    private static void WriteConcatFile(
        string path, List<string> files, double secondsPerFrame)
    {
        using var writer = new StreamWriter(path);
        writer.WriteLine("ffconcat version 1.0");
        foreach (var file in files)
        {
            // Escape backslashes and quotes for FFmpeg concat format
            var escaped = file.Replace("\\", "/").Replace("'", "\\'");
            writer.WriteLine($"file '{escaped}'");
            writer.WriteLine($"duration {secondsPerFrame:F6}");
        }
        // FFmpeg needs the last frame duplicated to avoid it being dropped
        if (files.Count > 0)
        {
            var last = files[^1].Replace("\\", "/").Replace("'", "\\'");
            writer.WriteLine($"file '{last}'");
        }
    }

    private (int exitCode, string stderr) RunFfMpeg(string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
                            ?? throw new InvalidOperationException("Failed to start FFmpeg process.");

        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, stderr);
    }
}

// -------------------------------------------------------------------------
// Natural sort comparer: frame2.jpg < frame10.jpg (not frame10 < frame2)
// -------------------------------------------------------------------------
public class NaturalSortComparer : IComparer<string>
{
    public int Compare(string? x, string? y)
    {
        if (x == null && y == null) 
            return 0;

        if (x == null) 
            return -1;

        if (y == null) 
            return 1;

        var xParts = SplitNumeric(x);
        var yParts = SplitNumeric(y);

        for (var i = 0; i < Math.Min(xParts.Count, yParts.Count); i++)
        {
            var cmp = xParts[i].isNumeric && yParts[i].isNumeric
                ? long.Parse(xParts[i].value).CompareTo(long.Parse(yParts[i].value))
                : string.Compare(xParts[i].value, yParts[i].value, StringComparison.OrdinalIgnoreCase);

            if (cmp != 0) return cmp;
        }

        return xParts.Count.CompareTo(yParts.Count);
    }

    private static List<(string value, bool isNumeric)> SplitNumeric(string s)
    {
        var parts = new List<(string, bool)>();
        var i = 0;
        while (i < s.Length)
        {
            var start = i;
            var isDigit = char.IsDigit(s[i]);
            while (i < s.Length && char.IsDigit(s[i]) == isDigit) i++;
            parts.Add((s[start..i], isDigit));
        }
        return parts;
    }
}
