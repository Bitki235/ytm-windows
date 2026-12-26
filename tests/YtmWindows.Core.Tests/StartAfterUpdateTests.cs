using YtmWindows.Core.Updates;

namespace YtmWindows.Core.Tests;

public sealed class StartAfterUpdateTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ytm-note-").FullName;
    private readonly Clock _clock = new();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Without_a_note_the_app_stays_closed_after_an_update() => Assert.False(new StartAfterUpdate(_folder, _clock).Take());

    [Fact]
    public void A_note_opens_the_app_once()
    {
        // Many rounds, as they only get in each other's way when they come at the very same moment
        for (var round = 0; round < 100; round++)
        {
            new StartAfterUpdate(_folder, _clock).Leave();
            _clock.Now += TimeSpan.FromSeconds(5);
            var results = Enumerable.Range(0, 8).AsParallel().WithDegreeOfParallelism(8).Select(_ => new StartAfterUpdate(_folder, _clock).Take()).ToList();
            Assert.Single(results, taken => taken);
            Assert.Empty(Directory.GetFiles(_folder));
        }
    }

    [Fact]
    public void An_old_note_opens_nothing_and_goes()
    {
        new StartAfterUpdate(_folder, _clock).Leave();
        _clock.Now += StartAfterUpdate.Lifetime;
        Assert.False(new StartAfterUpdate(_folder, _clock).Take());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_folder_that_is_not_there_yet_is_no_problem()
    {
        var note = new StartAfterUpdate(Path.Combine(_folder, "missing"), _clock);
        note.Leave();
        Assert.False(note.Take());
    }
}
