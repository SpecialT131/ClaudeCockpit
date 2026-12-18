// UpdateScheduleTests.cs – Tests für UpdateSchedule (Takt der Update-Prüfung)
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateScheduleTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Start.AddDays(5);

    [Fact]
    public void Erste_Pruefung_nicht_vor_zwei_Minuten()
    {
        Assert.False(UpdateSchedule.IsDue(Start + new TimeSpan(0, 1, 59), Start, null, true));
        Assert.True(UpdateSchedule.IsDue(Start + new TimeSpan(0, 2, 0), Start, null, true));
    }

    [Fact]
    public void Ohne_Automatik_nie_faellig()
    {
        Assert.False(UpdateSchedule.IsDue(Now, Start, null, false));
        Assert.False(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now - TimeSpan.FromDays(9), UpdateCheckOutcome.Current), false));
    }

    [Theory]
    [InlineData(UpdateCheckOutcome.Current, null)]
    [InlineData(UpdateCheckOutcome.HttpError, 429)]
    [InlineData(UpdateCheckOutcome.DownloadFailed, null)]
    [InlineData(UpdateCheckOutcome.Corrupt, null)]
    public void Antwort_alle_24_Stunden(UpdateCheckOutcome outcome, int? status)
    {
        Assert.False(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now - new TimeSpan(23, 59, 0), outcome, status), true));
        Assert.True(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now - TimeSpan.FromHours(24), outcome, status), true));
    }

    [Theory]
    [InlineData(UpdateCheckOutcome.NoResponse)]
    public void Ohne_Antwort_nach_einer_Stunde_erneut(UpdateCheckOutcome outcome)
    {
        Assert.False(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now - TimeSpan.FromMinutes(59), outcome), true));
        Assert.True(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now - TimeSpan.FromMinutes(60), outcome), true));
    }

    [Fact]
    public void Uhr_springt_Zukunft_haelt_nicht_Tage_auf()
    {
        Assert.True(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now.AddDays(3), UpdateCheckOutcome.Current), true));
        Assert.False(UpdateSchedule.IsDue(Now, Start, new UpdateCheckInfo(Now.AddMinutes(4), UpdateCheckOutcome.Current), true));
    }

    [Fact]
    public void Von_Hand_hoechstens_einmal_je_Minute()
    {
        Assert.True(UpdateSchedule.CanCheckNow(Now, null));
        Assert.False(UpdateSchedule.CanCheckNow(Now, Now - TimeSpan.FromSeconds(59)));
        Assert.True(UpdateSchedule.CanCheckNow(Now, Now - TimeSpan.FromSeconds(60)));
    }

    [Theory]
    [InlineData(UpdateCheckOutcome.Current, true)]
    [InlineData(UpdateCheckOutcome.Ignored, true)]
    [InlineData(UpdateCheckOutcome.Ready, true)]
    [InlineData(UpdateCheckOutcome.Untrusted, true)]
    [InlineData(UpdateCheckOutcome.HttpError, true)]
    [InlineData(UpdateCheckOutcome.NoResponse, false)]
    [InlineData(UpdateCheckOutcome.DownloadFailed, true)]
    [InlineData(UpdateCheckOutcome.Corrupt, true)]
    public void CountsAsAnswer_alle_Werte(UpdateCheckOutcome outcome, bool expected)
        => Assert.Equal(expected, UpdateSchedule.CountsAsAnswer(outcome));
}
