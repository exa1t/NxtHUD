using NxtHUD.Core.Stats;

namespace NxtHUD.Tests;

public class TopAppsTests
{
    private const long Mb = 1024 * 1024;

    private readonly List<int> _described = [];

    private TopApps Create(int cores = 4) => new(cores, process =>
    {
        _described.Add(process.Id);
        return (process.Image.ToUpperInvariant(), null);
    });

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static ProcessSample P(int id, string image, double cpuSeconds, long memory = 0, long started = 1) => new(id, started, image, S(cpuSeconds), memory);

    [Fact]
    public void Processor_time_is_a_share_of_all_cores_between_two_readings()
    {
        var top = Create();

        Assert.Null(top.Read([P(1, "a.exe", 100), P(2, "b.exe", 5)], S(10)).Cpu);
        var cpu = top.Read([P(1, "a.exe", 101), P(2, "b.exe", 9)], S(12)).Cpu!;

        Assert.Equal(["B.EXE", "A.EXE"], cpu.Select(app => app.Name));
        Assert.Equal(50, cpu[0].Value, 6);
        Assert.Equal(12.5, cpu[1].Value, 6);
    }

    [Fact]
    public void The_processes_of_one_app_count_together()
    {
        var top = Create();
        top.Read([P(1, "web.exe", 0), P(2, "Web.exe", 0), P(3, "game.exe", 0)], S(0));

        var (cpu, memory) = top.Read([P(1, "web.exe", 1, 300 * Mb), P(2, "Web.exe", 1, 400 * Mb), P(3, "game.exe", 1.5, 500 * Mb)], S(1));

        Assert.Equal(["WEB.EXE", "GAME.EXE"], cpu!.Select(app => app.Name));
        Assert.Equal(700.0 * Mb, memory[0].Value);
        Assert.Equal(["WEB.EXE", "GAME.EXE"], memory.Select(app => app.Name));
    }

    [Fact]
    public void Idle_time_idle_apps_and_squeezed_memory_are_left_out()
    {
        var top = Create();
        top.Read([P(0, "", 0), P(1, "a.exe", 7), P(9, "Memory Compression", 0)], S(0));

        var (cpu, memory) = top.Read([P(0, "", 4), P(1, "a.exe", 7), P(9, "Memory Compression", 0, 900 * Mb)], S(1));

        Assert.Empty(cpu!);
        Assert.Empty(memory);
    }

    [Fact]
    public void Only_the_first_few_are_listed_and_named()
    {
        var top = Create();
        var before = Enumerable.Range(1, 20).Select(i => P(i, $"{i}.exe", 0)).ToList();
        top.Read(before, S(0));

        var cpu = top.Read(before.Select(p => p with { CpuTime = S(p.Id / 100.0) }).ToList(), S(1)).Cpu!;

        Assert.Equal(["20.EXE", "19.EXE", "18.EXE"], cpu.Select(app => app.Name));
        Assert.Equal([20, 19, 18], _described);
    }

    [Fact]
    public void An_id_that_went_to_another_process_starts_afresh()
    {
        var top = Create(1);
        top.Read([P(1, "old.exe", 1000)], S(0));

        var cpu = top.Read([P(1, "new.exe", 0.25, started: 2)], S(1)).Cpu!;

        Assert.Equal(25, Assert.Single(cpu).Value, 6);
    }

    [Fact]
    public void When_windows_lists_nothing_the_next_reading_is_a_first_one()
    {
        var top = Create();
        top.Read([P(1, "a.exe", 1000)], S(0));

        var (cpu, memory) = top.Read([], S(1));
        Assert.Null(cpu);
        Assert.Empty(memory);
        Assert.Null(top.Read([P(1, "a.exe", 1001)], S(2)).Cpu);
    }
}
