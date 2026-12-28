using SharpConsoleUI;
using SharpConsoleUI.Configuration;
using SharpConsoleUI.Drivers;
using SharpConsoleUI.Surfaces;
using cxgpu.Configuration;
using cxgpu.Dashboard;
using cxgpu.Gpu;

namespace cxgpu.Tests;

/// <summary>
/// Runs the real dashboard without a terminal and resizes it: the spec sheet and the graphs stand side
/// by side when there is room, and below each other when there is not, whatever the size was at the start.
/// </summary>
public class ResponsiveLayoutTests
{
    private sealed class TwoCards : IGpuStatsProvider
    {
        private static GpuSample Card(int index) => new(index, 40, 50, 12000, 24000, 60, 200, 350, 30, 1900, 9500);

        public int Reads;

        public GpuSnapshot ReadSnapshot()
        {
            Interlocked.Increment(ref Reads);
            return new([Card(0), Card(1)], []);
        }

        public IReadOnlyList<GpuDeviceInfo> ReadDeviceInfo() =>
            [.. new[] { 0, 1 }.Select(i => new GpuDeviceInfo(i, $"Card {i}", "1.0", "BIOS 7", "4.0 x16", "13", 24000, 350, 90))];
    }

    private sealed class App : IDisposable
    {
        private readonly ConsoleWindowSystem _system;
        private readonly IDisposable _running;
        public HeadlessConsoleDriver Driver { get; }
        public TwoCards Cards { get; } = new();

        public App(int width)
        {
            Driver = new HeadlessConsoleDriver(width, 40);
            _system = new ConsoleWindowSystem(Driver, options: new ConsoleWindowSystemOptions(ShowTopPanel: false, ShowBottomPanel: false));
            var dashboard = new DashboardWindow(_system, Cards, new CxgpuConfig());
            dashboard.Create();
            _running = _system.RunInBackground();
        }

        public string Screen => _system.ComposedSurface().ToText();

        /// <summary>The spec sheet and the graphs share a row only when they are beside each other.</summary>
        public bool IsWide => Screen.Split('\n').Any(line => line.IndexOf("Driver", StringComparison.Ordinal) is >= 0 and < 20 && line.Contains("select GPU"));

        public void Key(ConsoleKey key, char c = '\0') => Driver.SimulateKeyPress(new ConsoleKeyInfo(c, key, false, false, false));

        public async Task Until(Func<bool> done, string what)
        {
            for (int i = 0; i < 100; i++)
            {
                if (done()) return;
                await Task.Delay(50);
            }
            Assert.Fail($"{what}:\n{Screen}");
        }

        public void Dispose() => _running.Dispose();
    }

    [Fact]
    public async Task GrowingAndShrinkingSwitchTheLayout()
    {
        using var app = new App(90);
        await app.Until(() => app.Screen.Contains("Driver") && !app.IsWide, "Starts narrow");
        app.Driver.SimulateScreenResize(150, 40);
        await app.Until(() => app.IsWide, "Never became wide");
        app.Driver.SimulateScreenResize(90, 40);
        await app.Until(() => app.Screen.Contains("Driver") && !app.IsWide, "Never became narrow again");
    }

    [Fact]
    public async Task ResizingDoesNotAskTheCardsAtEveryStep()
    {
        using var app = new App(90);
        await app.Until(() => app.Screen.Contains("Driver"), "Starts");
        int before = app.Cards.Reads;
        for (int width = 91; width <= 150; width++) app.Driver.SimulateScreenResize(width, 40);
        await app.Until(() => app.IsWide, "Never became wide");
        Assert.InRange(app.Cards.Reads - before, 0, 10);
    }

    [Fact]
    public async Task AResizeOnAnotherTabIsThereWhenTheOverviewComesBack()
    {
        using var app = new App(90);
        await app.Until(() => app.Screen.Contains("Driver"), "Starts");
        app.Key(ConsoleKey.F3);
        await app.Until(() => app.Screen.Contains("PID"), "Never showed the processes");
        app.Driver.SimulateScreenResize(150, 40);
        await Task.Delay(300);
        app.Key(ConsoleKey.F2);
        await app.Until(() => app.IsWide, "The overview stayed narrow");
    }

    [Fact]
    public async Task TheNarrowSpecSheetSurvivesTheFleetDashboard()
    {
        using var app = new App(90);
        await app.Until(() => app.Screen.Contains("Driver"), "Starts");
        app.Key(ConsoleKey.Oem4, '[');
        await app.Until(() => !app.Screen.Contains("Driver"), "Never showed the fleet");
        app.Key(ConsoleKey.D1, '1');
        await app.Until(() => app.Screen.Contains("Driver"), "The spec sheet was lost");
    }
}
