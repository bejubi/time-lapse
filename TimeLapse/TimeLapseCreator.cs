using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;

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
        Resolution? resolution = null,
        float brightnessThreshold = 0.1f)
    {
        // Validate inputs
        if (!Directory.Exists(inputFolder))
            return TimeLapseResult.Failure($"Input folder not found: {inputFolder}");

        var jpgFiles = GetSortedJpgFiles(inputFolder, brightnessThreshold);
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

    /// <summary>
    /// Returns JPG files sorted naturally, excluding images below the brightness threshold.
    /// </summary>
    /// <param name="folder">Folder to scan</param>
    /// <param name="brightnessThreshold">0.0–1.0; files with average brightness below this are excluded (default: 0.1)</param>
    /// <param name="sampleStep">Pixel sampling step — higher = faster but less accurate (default: 10)</param>
    private static List<string> GetSortedJpgFiles(string folder,
        float brightnessThreshold = 0.1f,
        int sampleStep = 10)
    {
        return Directory
            .EnumerateFiles(folder, "*.jpg", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(folder, "*.jpeg", SearchOption.TopDirectoryOnly))

            .Where(f => !IsTooDark(f, brightnessThreshold, sampleStep))
            .OrderBy(f => f, new NaturalSortComparer()) // handles frame1, frame2, ..., frame10 correctly
            .ToList();
    }

    /// <summary>
    /// Returns true if the image's average perceptual brightness is below the threshold.
    /// Uses ITU-R BT.709 luminance weights (the standard for sRGB/HDTV content).
    /// </summary>
    private static bool IsTooDark(string filePath, float threshold, int sampleStep)
    {
        try
        {
            using var bitmap = new Bitmap(filePath);

            // Lock bits for fast direct memory access (much faster than GetPixel)
            var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var bitmapData = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

            double totalLuminance = 0;
            long sampledPixels = 0;

            unsafe
            {
                var ptr = (byte*)bitmapData.Scan0.ToPointer();
                var stride = bitmapData.Stride;

                for (var y = 0; y < bitmap.Height; y += sampleStep)
                {
                    var row = ptr + y * stride;
                    for (var x = 0; x < bitmap.Width; x += sampleStep)
                    {
                        var pixel = row + x * 4; // 4 bytes per pixel: B G R A
                        var b = pixel[0];
                        var g = pixel[1];
                        var r = pixel[2];

                        // ITU-R BT.709 perceptual luminance weights
                        // Human eyes are most sensitive to green, least to blue
                        var luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                        totalLuminance += luminance;
                        sampledPixels++;
                    }
                }
            }

            bitmap.UnlockBits(bitmapData);

            if (sampledPixels == 0) return true; // Treat unreadable images as too dark

            var averageLuminance = totalLuminance / sampledPixels;
            var tooÅDark = averageLuminance < threshold;

            if (tooÅDark)
                Console.WriteLine($"  [Skipped] {Path.GetFileName(filePath)} — brightness {averageLuminance:F3} < threshold {threshold:F3}");

            return tooÅDark;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [Warning] Could not analyze {Path.GetFileName(filePath)}: {ex.Message}");
            return false; // Include the file if we can't read it
        }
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
        Resolution? resolution)
    {
        var scaleFilter = resolution != null
            ? $"-vf \"scale={resolution.X}:{resolution.Y}:flags=lanczos\""
            : string.Empty;

        // -framerate: input FPS (how fast to read images)
        // -c:v libx264: H.264 codec, widely compatible
        // -crf: quality (18=high quality, 28=smaller file)
        // -pix_fmt yuv420p: required for QuickTime/browser compatibility
        return $"-y -framerate {frameRate} -i \"{inputPattern}\" {scaleFilter} -c:v libx264 -crf {quality} -pix_fmt yuv420p \"{outputFile}\"";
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

    public class Resolution
    {
        public int X { get; set; }
        public int Y { get; set; }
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
