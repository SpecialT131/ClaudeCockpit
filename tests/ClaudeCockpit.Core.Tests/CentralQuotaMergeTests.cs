// CentralQuotaMergeTests.cs – Kontingent der Zentrale je Fenster
// Zweck: Fix „Kontingent springt beim Wechsel der Sitzung“: Ein Cockpit, dessen Claude länger
//        nichts gefragt hat, meldet einen alten, niedrigeren Wert mit frischem Zeitstempel. Geprüft: je Fenster gewinnt der
//        spätere Zeitraum (ResetsAt), im selben Zeitraum die höhere Prozentzahl; ohne ResetsAt das spätere At; Fenster aus
//        verschiedenen Cockpits werden vereinigt; je Fenster eine totale Ordnung, nichts wird hochgehalten.
// Stand: 2026-12-02
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralQuotaMergeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset R = T0.AddDays(3);

    private static StatusQuotaWindow W(string name, int percent, DateTimeOffset? resets) => new(name, percent, resets);

    private static StatusQuota Q(DateTimeOffset at, params StatusQuotaWindow[] windows) => new(windows, at);

    private static CockpitStatus Status(int pid, StatusQuota? quota) => new(
        CockpitStatusKinds.Session, pid, 1000 + pid, 0, null, null, null, null, CockpitStates.Idle, null, null, null, null,
        null, null, null, 0, quota, null, T0);

    private static StatusQuotaWindow Only(StatusQuota? quota, string name) => Assert.Single(quota!.Windows, w => w.Name == name);

    [Fact]
    public void Meldung_des_Owners_96_gegen_86_im_selben_Zeitraum()
    {
        var a = Status(1, Q(T0, W("seven_day", 96, R)));
        var b = Status(2, Q(T0.AddMinutes(5), W("seven_day", 86, R)));
        Assert.Equal(96, Only(CentralQuota.Latest([a, b]), "seven_day").Percent);
        Assert.Equal(96, Only(CentralQuota.Latest([b, a]), "seven_day").Percent);
    }

    [Fact]
    public void Neuer_Zeitraum_gewinnt_auch_mit_kleinerer_Prozentzahl()
    {
        var a = Status(1, Q(T0, W("seven_day", 96, R)));
        var b = Status(2, Q(T0.AddMinutes(-5), W("seven_day", 3, R.AddDays(7))));
        var result = CentralQuota.Latest([a, b]);
        Assert.Equal(3, Only(result, "seven_day").Percent);
        Assert.Equal(R.AddDays(7), Only(result, "seven_day").ResetsAt);
        Assert.Equal(3, Only(CentralQuota.Latest([b, a]), "seven_day").Percent);
    }

    [Fact]
    public void Ohne_ResetsAt_zaehlt_nur_wenn_keiner_ein_ResetsAt_hat()
    {
        var a = Status(1, Q(T0, W("seven_day", 96, R)));
        var b = Status(2, Q(T0.AddMinutes(5), W("seven_day", 40, null)));
        Assert.Equal(96, Only(CentralQuota.Latest([a, b]), "seven_day").Percent);   // mit ResetsAt geht vor, auch bei älterem At
        Assert.Equal(96, Only(CentralQuota.Latest([b, a]), "seven_day").Percent);
        // Keiner hat ResetsAt: das spätere At.
        var c = Status(3, Q(T0.AddMinutes(-5), W("seven_day", 30, null)));
        Assert.Equal(40, Only(CentralQuota.Latest([b, c]), "seven_day").Percent);
        Assert.Equal(40, Only(CentralQuota.Latest([c, b]), "seven_day").Percent);
        // Gleiches At ohne ResetsAt: das erste.
        var d = Status(4, Q(T0, W("seven_day", 10, null)));
        var e = Status(5, Q(T0, W("seven_day", 20, null)));
        Assert.Equal(10, Only(CentralQuota.Latest([d, e]), "seven_day").Percent);
    }

    [Fact]
    public void Fenster_verschiedener_Cockpits_werden_vereinigt_und_nach_Name_sortiert()
    {
        var a = Status(1, Q(T0, W("seven_day", 96, R)));
        var b = Status(2, Q(T0.AddMinutes(5), W("five_hour", 12, T0.AddHours(2))));
        var result = CentralQuota.Latest([a, b])!;
        Assert.Equal(["five_hour", "seven_day"], result.Windows.Select(w => w.Name));
        Assert.Equal(T0.AddMinutes(5), result.At);
        Assert.Equal(["five_hour", "seven_day"], CentralQuota.Latest([b, a])!.Windows.Select(w => w.Name));
    }

    [Fact]
    public void Gleichstand_nimmt_das_erste_und_der_Inhalt_bleibt_gleich()
    {
        var a = Status(1, Q(T0, W("seven_day", 50, R)));
        var b = Status(2, Q(T0, W("seven_day", 50, R)));
        var ab = CentralQuota.Latest([a, b])!;
        var ba = CentralQuota.Latest([b, a])!;
        Assert.Equal(ab.At, ba.At);
        Assert.Equal(ab.Windows, ba.Windows);
        // Gleiche Prozentzahl, späteres At gewinnt (nur At des Kontingents unterscheidet).
        var c = Status(3, Q(T0.AddMinutes(1), W("seven_day", 50, R)));
        Assert.Equal(T0.AddMinutes(1), CentralQuota.Latest([a, c])!.At);
    }

    [Fact]
    public void Unbekannter_Fenstername_wird_wie_jeder_andere_behandelt()
    {
        var a = Status(1, Q(T0, W("spend_limit", 80, R)));
        var b = Status(2, Q(T0.AddMinutes(5), W("spend_limit", 60, R)));
        Assert.Equal(80, Only(CentralQuota.Latest([a, b]), "spend_limit").Percent);
    }

    [Fact]
    public void Eintraege_ohne_Fenster_zaehlen_nicht_und_At_ist_das_spaeteste_mit_Fenster()
    {
        var a = Status(1, Q(T0, W("seven_day", 96, R)));
        var empty = Status(2, new StatusQuota([], T0.AddHours(1)));
        var result = CentralQuota.Latest([a, empty, Status(3, null), null!])!;
        Assert.Equal(T0, result.At);
        Assert.Null(CentralQuota.Latest([empty]));
    }

    [Fact]
    public void Mit_und_ohne_ResetsAt_ist_in_allen_Reihenfolgen_gleich()   // totale Ordnung je Fenster
    {
        // Mit ResetsAt R (50 %, At 10:00), ohne (90 %, At 11:00), mit ResetsAt R (60 %, At 09:00): Einträge ohne ResetsAt
        // zählen nicht, sobald einer eins hat; unter den übrigen die höhere Prozentzahl.
        var x = Status(1, Q(T0, W("seven_day", 50, R)));
        var y = Status(2, Q(T0.AddHours(1), W("seven_day", 90, null)));
        var z = Status(3, Q(T0.AddHours(-1), W("seven_day", 60, R)));
        CockpitStatus[][] orders = [[x, y, z], [x, z, y], [y, x, z], [y, z, x], [z, x, y], [z, y, x]];
        foreach (var order in orders)
        {
            var result = CentralQuota.Latest(order)!;
            Assert.Equal(60, Only(result, "seven_day").Percent);
            Assert.Equal(R, Only(result, "seven_day").ResetsAt);
        }
    }

}
