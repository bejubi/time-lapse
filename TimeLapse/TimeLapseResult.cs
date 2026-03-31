namespace TimeLapse;

public class TimeLapseResult
{
    public bool IsSuccess { get; private init; }
    public string OutputFile { get; private init; } = string.Empty;
    public string ErrorMessage { get; private init; } = string.Empty;
    public int FrameCount { get; private init; }
    public int FrameRate { get; private init; }
    public TimeSpan Duration => TimeSpan.FromSeconds((double)FrameCount / Math.Max(1, FrameRate));

    public static TimeLapseResult Success(string file, int frames, int fps) =>
        new()
        {
            IsSuccess = true, 
            OutputFile = file, 
            FrameCount = frames, 
            FrameRate = fps
        };

    public static TimeLapseResult Failure(string error) =>
        new()
        {
            IsSuccess = false, 
            ErrorMessage = error
        };

    public override string ToString() => IsSuccess
        ? $"✅ Created: {OutputFile} | {FrameCount} frames @ {FrameRate}fps | Duration: {Duration:mm\\:ss}"
        : $"❌ Error: {ErrorMessage}";
}