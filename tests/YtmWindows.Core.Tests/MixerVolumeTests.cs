using YtmWindows.Core.Playback;

namespace YtmWindows.Core.Tests;

public class MixerVolumeTests
{
    private sealed class FakeSession(string id) : IMixerSession
    {
        public string Id => id;
        public double Volume { get; set; } = 1; // what Windows gives a session it does not know
    }

    [Fact]
    public void A_new_session_gets_the_saved_volume()
    {
        var session = new FakeSession("a");
        var mixer = new MixerVolume(0.05);

        mixer.Sync([session]);

        Assert.Equal(0.05, session.Volume);
        Assert.Equal(0.05, mixer.Volume);
    }

    [Fact]
    public void Without_a_session_nothing_changes()
    {
        var mixer = new MixerVolume(0.3);

        mixer.Sync([]);

        Assert.Equal(0.3, mixer.Volume);
    }

    [Fact]
    public void A_change_in_the_mixer_is_kept_for_the_next_session()
    {
        var first = new FakeSession("a");
        var mixer = new MixerVolume(1);
        mixer.Sync([first]);

        first.Volume = 0.42f; // as Windows hands it out: 0.41999998…
        mixer.Sync([first]);
        Assert.Equal(0.42, mixer.Volume);

        var next = new FakeSession("b");
        mixer.Sync([next]);
        Assert.Equal(0.42, next.Volume);
    }

    [Fact]
    public void Rounding_is_not_a_change()
    {
        var session = new FakeSession("a");
        var mixer = new MixerVolume(0.123);
        mixer.Sync([session]);

        session.Volume = 0.123f;
        mixer.Sync([session]);

        Assert.Equal(0.123, mixer.Volume);
    }

    [Fact]
    public void The_session_of_the_device_before_does_not_bring_its_volume_back()
    {
        var before = new FakeSession("speakers");
        var after = new FakeSession("headphones");
        var mixer = new MixerVolume(0.8);
        mixer.Sync([before]);
        mixer.Sync([before, after]);

        after.Volume = 0.2;
        mixer.Sync([before, after]);
        mixer.Sync([before, after]);

        Assert.Equal(0.2, mixer.Volume);
        Assert.Equal(0.8, before.Volume);
    }

    [Fact]
    public void A_change_and_a_new_session_at_the_same_time_use_the_changed_volume()
    {
        var before = new FakeSession("speakers");
        var after = new FakeSession("headphones");
        var mixer = new MixerVolume(1);
        mixer.Sync([before]);

        before.Volume = 0.5;
        mixer.Sync([after, before]);

        Assert.Equal(0.5, after.Volume);
    }

    [Fact]
    public void What_Windows_lowers_during_a_call_is_not_kept()
    {
        var time = new ManualTime();
        var session = new FakeSession("a");
        var mixer = new MixerVolume(0.6, time);
        mixer.Sync([session]);

        mixer.SetDucked(true);
        session.Volume = 0.12;
        mixer.Sync([session]);
        Assert.Equal(0.6, mixer.Volume);

        mixer.SetDucked(false); // the volume comes back step by step
        session.Volume = 0.3;
        mixer.Sync([session]);
        Assert.Equal(0.6, mixer.Volume);

        session.Volume = 0.6;
        time.Now += MixerVolume.AfterCall;
        mixer.Sync([session]);
        Assert.Equal(0.6, mixer.Volume);
        Assert.Equal(0.6, session.Volume);
    }

    [Fact]
    public void What_the_user_changes_during_a_call_counts_after_it()
    {
        var time = new ManualTime();
        var session = new FakeSession("a");
        var mixer = new MixerVolume(0.6, time);
        mixer.Sync([session]);

        mixer.SetDucked(true);
        session.Volume = 0.9;
        mixer.Sync([session]);
        mixer.SetDucked(false);
        time.Now += MixerVolume.AfterCall;
        mixer.Sync([session]);

        Assert.Equal(0.9, mixer.Volume);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
