// TasksStatePumpParityTests.cs
// Stand: 2026-11-22
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TasksStatePumpParityTests
{
    /// <summary>Nachbau der Merker des alten Fensters (UI-Thread, Seite bereit, Dienst vorhanden).</summary>
    private sealed class OldWindow
    {
        private bool _reading;
        private bool _readAgain;
        private string? _sentState;
        private bool _poll;

        public bool AnySuccess { get; private set; }

        public bool HasSent => _sentState is not null;

        public TimeSpan? Poll => _poll ? TasksStatePump.PollInterval : null;

        /// <summary>RequestState: true = ein Lesen startet.</summary>
        public bool Request()
        {
            if (_reading)
            {
                _readAgain = true;
                return false;
            }
            _reading = true;
            return true;
        }

        /// <summary>Ende von ReadStateAsync (json null = gescheitert): gesendet?, startet ein Nachholen?</summary>
        public (bool Send, bool Again) Done(string? json, bool anyRunning, bool runnerSelf)
        {
            _reading = false;
            var send = false;
            if (json is not null)
            {
                // Deliver
                _poll = anyRunning || !runnerSelf;
                AnySuccess = true;
                if (!string.Equals(json, _sentState, StringComparison.Ordinal))
                {
                    _sentState = json;
                    send = true;
                }
            }
            if (!_readAgain) return (send, false);
            _readAgain = false;
            return (send, Request());
        }

        /// <summary>SendHandshake: _sentState = null (danach RequestState als eigener Schritt).</summary>
        public void Handshake() => _sentState = null;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(12)]   // die erste Folge, die mit einem gescheiterten Lesen beginnt
    public void Pumpe_in_Full_wie_das_alte_Fenster(int seed)
    {
        var random = new Random(seed);
        var old = new OldWindow();
        var pump = new TasksStatePump(slowRefresh: false);
        var reading = false;
        string[] states = ["{a}", "{b}", "{c}"];

        for (var step = 0; step < 600; step++)
        {
            var op = random.Next(10);
            if (op < 3)
            {
                var started = pump.Request();
                Assert.Equal(old.Request(), started);
                reading |= started;
            }
            else if (op < 8 && reading)
            {
                var failed = random.Next(7) == 0;
                var json = failed ? null : states[random.Next(states.Length)];
                var anyRunning = random.Next(2) == 0;
                var runnerSelf = random.Next(3) != 0;
                var hadSuccess = old.AnySuccess;
                var (send, again) = old.Done(json, anyRunning, runnerSelf);
                var result = json is null ? pump.Failed() : pump.Completed(json, anyRunning, runnerSelf);
                Assert.Equal(send, result.Send);
                Assert.Equal(again, result.ReadAgain);
                if (json is null && !hadSuccess)
                {
                    // gewollt anders – die Pumpe hält den 2-s-Takt, das alte Fenster hatte keinen.
                    Assert.Null(old.Poll);
                    Assert.Equal(TasksStatePump.PollInterval, result.Poll);
                }
                else
                {
                    Assert.Equal(old.Poll, result.Poll);
                }
                reading = again;
            }
            else if (op == 9)
            {
                old.Handshake();
                pump.Reset();
            }
            Assert.Equal(old.HasSent, pump.HasSent);
            if (old.AnySuccess) Assert.Equal(old.Poll, pump.Poll);
        }
    }

    [Fact]
    public void Folgen_decken_alle_Zweige_ab()
    {
        // Prüft den Generator: über alle Folgen kommen Senden, Nicht-Senden, Nachholen und Fehler mit und ohne Vorgeschichte vor.
        // „Fehler zuerst“ kommt hier nur in Folge 12 vor.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var seed in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 12 })
        {
            var random = new Random(seed);
            var pump = new TasksStatePump(slowRefresh: false);
            var reading = false;
            var success = false;
            for (var step = 0; step < 600; step++)
            {
                var op = random.Next(10);
                if (op < 3)
                {
                    var started = pump.Request();
                    reading |= started;
                    if (!started) seen.Add("vorgemerkt");
                }
                else if (op < 8 && reading)
                {
                    var failed = random.Next(7) == 0;
                    var json = failed ? null : new[] { "{a}", "{b}", "{c}" }[random.Next(3)];
                    var anyRunning = random.Next(2) == 0;
                    var runnerSelf = random.Next(3) != 0;
                    var result = json is null ? pump.Failed() : pump.Completed(json, anyRunning, runnerSelf);
                    seen.Add(json is null ? (success ? "Fehler nach Erfolg" : "Fehler zuerst") : result.Send ? "gesendet" : "gleich");
                    if (result.ReadAgain) seen.Add("nachgeholt");
                    success |= json is not null;
                    reading = result.ReadAgain;
                }
                else if (op == 9)
                {
                    pump.Reset();
                    seen.Add("Handschlag");
                }
            }
        }
        foreach (var branch in new[] { "vorgemerkt", "Fehler zuerst", "Fehler nach Erfolg", "gesendet", "gleich", "nachgeholt", "Handschlag" })
            Assert.Contains(branch, seen);
    }
}
