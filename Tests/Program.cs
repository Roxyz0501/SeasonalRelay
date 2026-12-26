using SeasonalRelay;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "SeasonalRelay", "SeasonalRelay.csproj"))) root = root.Parent;
        var output = Directory.CreateDirectory(Path.Combine(root!.FullName, "test-output")).FullName;
        int total = 0;
        void Report(string name, int checks)
        {
            Console.WriteLine($"{name}: {checks}");
            total += checks;
        }
        Report("Relay", RelayTests.Run());
        Report("IPC", IpcTests.Run());
        Report("Storage", StorageTests.Run());
        Report("Locales", LocaleTests.Run());
        Report("UI", UiTests.Run(output));
        Console.WriteLine($"Passed {total} checks");
    }
}
