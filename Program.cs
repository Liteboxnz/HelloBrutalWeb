CubeRenderer.Start();

FrameLoop.Run((dt, width, height) =>
{
    CubeRenderer.Frame(width, height, (float)dt);
    return true;
});

public static partial class FrameLoop
{
    static Func<double, int, int, bool>? frame;
    static double lastTimestamp;

    public static void Run(Func<double, int, int, bool> onFrame) => frame = onFrame;

    [System.Runtime.InteropServices.JavaScript.JSExport]
    public static bool Tick(double timestampMs, int width, int height)
    {
        if (frame is null)
            return false;

        var dt = lastTimestamp == 0 ? 0 : (timestampMs - lastTimestamp) / 1000.0;
        lastTimestamp = timestampMs;
        return frame(dt, Math.Max(width, 1), Math.Max(height, 1));
    }
}
