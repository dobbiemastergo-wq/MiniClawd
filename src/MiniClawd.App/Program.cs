namespace MiniClawd.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // One crab at a time: a second launch just exits.
        using var single = new Mutex(initiallyOwned: true, @"Local\MiniClawd.SingleInstance", out var isFirst);
        if (!isFirst) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext());
    }
}
