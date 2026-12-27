// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The LEAF window (parity rows U1, U3, W6; WP-I), on PZA's Meitou UI: the RE_Kenshi plugin's window (LEAF\src\LeafWindow.cpp at c98059c, read
// only) with the same pages, controls, values and texts, CONTROLS ONLY (the user, 2026-11-16: no Beep / pixel-cape preview on Meitou):
//   Main    Liveliness (5), Wind (4), Storm wind, Beads (LEAF's master switch), Reload ini, Close
//   Cape    4 feels, 8 sliders, Weapons, Backpack, Save + 3 slots (for hand-rigged capes: saved now, used when Meitou has them)
//   Coats   On / Off, By armour, 3 feels, 6 sliders, Swing, Moving now
//   Packs   On / Off, 3 feels, 5 sliders, the chest's 3 presets, Moving now
//   ?       the plugin's help pages (Meitou's own Main and Handy pages), all in one scrolling list
// Left out: Cloth copies and Copy method (and Shift+U / Shift+N): Meitou draws no garment copies, LEAF drives the garment's own bones.
// Where each value goes: the page's switches (Liveliness, Wind, Storm wind, Beads, Coats / Packs On, Chest) are Settings > Mods settings,
// set through the page's own group (so the page shows them and Meitou keeps them); every other value is the plugin's LEAF.ini key in the
// mod's own LEAF.ini (LeafLive.WriteOwn), which live drivers take on their next step.
// Window rules (the PZA UI rules): F7 / Escape / drag / keyboard hand-back from the host (PZA's Meitou UI); place and
// small form remembered (settings); "-" and a title double click minimize to the small LEAF button (drag, wheel = opacity, click = back);
// Shift+O restores from it; hover help on every control; picking an option never closes the window; selected options carry "> ".
using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using PZA.LEAF.Meitou.Cloth;
using PZA.MeitouUi;
using L = PZA.MeitouUi.PzaLayout;

namespace PZA.LEAF.Meitou.Ui;

public static class LeafWindow
{
    public const string Id = "pza.leaf";
    public static PzaWindow Window = null!;
    public static PzaTinyButton Tiny = null!;
    static LeafSettings S => LeafMod.Settings!;

    // ---- the plugin's tables (LeafWindow.cpp c98059c: kSliders, kFeels, kCoatFeels, kPackFeels; Settings.h defaults for an unset key) ----

    public sealed record Slider(string Key, string Label, float Lo, float Hi, float Reset, float Unset, int Dec, string Tip, int Page);

    public static readonly Slider[] Sliders =
    [
        new("CapeBend", "slider.bend", 0f, 1f, 0.06f, 0.06f, 2, "tip.slider.bend", 1),
        new("CapeInertia", "slider.inertia", 0f, 1f, 0.45f, 0.45f, 2, "tip.slider.inertia", 1),
        new("CapeShear", "slider.shear", -1f, 1f, 0.10f, 0.10f, 2, "tip.slider.shear", 1),
        new("CapeDamp", "slider.damp", 0f, 0.3f, 0.10f, 0.10f, 2, "tip.slider.damp", 1),
        new("CapeGravity", "slider.gravity", 0.2f, 2f, 0.85f, 0.85f, 2, "tip.slider.gravity", 1),
        new("CapeDrag", "slider.drag", 0f, 0.15f, 0.03f, 0.03f, 3, "tip.slider.drag", 1),
        new("CapeWind", "slider.wind", 0f, 6f, 2.50f, 2.50f, 1, "tip.slider.wind", 1),
        new("CapeBack", "slider.back", 0f, 4f, 1.60f, 0.90f, 2, "tip.slider.back", 1),
        new("AutoRigWeight", "slider.ar.weight", 0.3f, 2f, 0.90f, 0.90f, 2, "tip.slider.ar.weight", 2),
        new("AutoRigDrag", "slider.ar.drag", 0f, 0.3f, 0.09f, 0.09f, 3, "tip.slider.ar.drag", 2),
        new("AutoRigStretch", "slider.ar.stretch", 1f, 1.5f, 1.15f, 1.15f, 2, "tip.slider.ar.stretch", 2),
        new("AutoRigHold", "slider.ar.hold", 0f, 0.2f, 0.01f, 0.01f, 3, "tip.slider.ar.hold", 2),
        new("AutoRigWind", "slider.ar.wind", 0f, 4f, 1.00f, 1.00f, 1, "tip.slider.ar.wind", 2),
        new("AutoRigCell", "slider.ar.cell", 1f, 4f, 2.00f, 2.00f, 1, "tip.slider.ar.cell", 2),
        new("PackSwayPct", "slider.pk.pct", 0f, 300f, 100f, 100f, 0, "tip.slider.pk.pct", 3),
        new("PackSwayHz", "slider.pk.hz", 0.5f, 6f, 2.20f, 2.20f, 1, "tip.slider.pk.hz", 3),
        new("PackSwayDamp", "slider.pk.damp", 0.05f, 1.5f, 0.35f, 0.35f, 2, "tip.slider.pk.damp", 3),
        new("PackSwayMaxDeg", "slider.pk.deg", 0f, 30f, 12f, 12f, 0, "tip.slider.pk.deg", 3),
        new("PackSwayBob", "slider.pk.bob", 0f, 1f, 0.25f, 0.25f, 2, "tip.slider.pk.bob", 3),
    ];

    public sealed record Feel(string Log, string Name, string Tip, string[] Keys, float[] Vals);

    static readonly string[] CapeKeys = ["CapeShear", "CapeDamp", "CapeBend", "CapeInertia"];
    public static readonly Feel[] CapeFeels =
    [
        new("H Normal", "feel.h", "tip.feel.h", CapeKeys, [0.10f, 0.10f, 0.06f, 0.45f]),
        new("E Soft drape", "feel.e", "tip.feel.e", CapeKeys, [0.10f, 0.12f, 0.10f, 0.45f]),
        new("F Lively", "feel.f", "tip.feel.f", CapeKeys, [0.10f, 0.05f, 0.04f, 0.45f]),
        new("G Light", "feel.g", "tip.feel.g", CapeKeys, [0.05f, 0.10f, 0.04f, 0.30f]),
    ];
    static readonly string[] CoatKeys = ["AutoRigWeight", "AutoRigDrag", "AutoRigStretch", "AutoRigHold"];
    public static readonly Feel[] CoatFeels =
    [
        new("Dustcoat", "cfeel.dust", "tip.cfeel.dust", CoatKeys, [0.90f, 0.09f, 1.15f, 0.01f]),
        new("Heavy wool", "cfeel.wool", "tip.cfeel.wool", CoatKeys, [1.10f, 0.07f, 1.08f, 0.03f]),
        new("Light linen", "cfeel.linen", "tip.cfeel.linen", CoatKeys, [0.80f, 0.13f, 1.18f, 0.00f]),
    ];
    static readonly string[] PackKeys = ["PackSwayHz", "PackSwayDamp", "PackSwayPct", "PackSwayMaxDeg", "PackSwayBob"];
    public static readonly Feel[] PackFeels =
    [
        new("Light satchel", "pfeel.light", "tip.pfeel.light", PackKeys, [2.8f, 0.30f, 110f, 14f, 0.20f]),
        new("Standard", "pfeel.std", "tip.pfeel.std", PackKeys, [2.2f, 0.35f, 100f, 12f, 0.25f]),
        new("Heavy load", "pfeel.heavy", "tip.pfeel.heavy", PackKeys, [1.5f, 0.50f, 90f, 9f, 0.30f]),
    ];
    // the chest: Meitou's Chest.cs presets (the page's ChestPreset), named as the plugin's three buttons
    static readonly (string Option, string Name, string Tip)[] Chests =
        [("Firm", "chest.firm", "tip.chest.firm"), ("Soft", "chest.soft", "tip.chest.soft"), ("Loose", "chest.bouncy", "tip.chest.bouncy")];

    static readonly string[] LiveKeys = ["live.calm", "live.gentle", "live.normal", "live.lively", "live.dramatic"];
    static readonly string[] LiveTips = ["tip.live.calm", "tip.live.gentle", "tip.live.normal", "tip.live.lively", "tip.live.dramatic"];
    static readonly string[] WindKeys = ["wind.off", "wind.low", "wind.normal", "wind.high"];
    static readonly string[] WindTips = ["tip.wind.off", "tip.wind.low", "tip.wind.normal", "tip.wind.high"];
    const int NPre = 3;
    const int Positions = 101;

    // ---- layout ----

    static string Row(string name, double y, int n, double h = 0.075)
    {
        // n equal buttons across the page
        const double x0 = 0.03, inner = 0.94, gap = 0.02;
        double w = (inner - (n - 1) * gap) / n;
        return string.Concat(Enumerable.Range(0, n).Select(i => L.Button(name + i.ToString(CultureInfo.InvariantCulture), x0 + i * (w + gap), y, w, h)));
    }

    static string SliderRow(int i, double y, double h) =>
        L.Text("lbSl" + I(i), 0.03, y, 0.31, h) +
        L.Slider("Sl" + I(i), 0.35, y + h * 0.15, 0.52, h * 0.7, Positions, Pos(Sliders[i], Value(Sliders[i]))) +
        L.Button("Rs" + I(i), 0.89, y, 0.08, h);

    static string SliderRows(int page, double y, double step, double h)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < Sliders.Length; i++)
            if (Sliders[i].Page == page) { sb.Append(SliderRow(i, y, h)); y += step; }
        return sb.ToString();
    }

    public static string LayoutXml() => L.Doc(L.WindowMin("Root", "LEAF", 0.012, 0.11, 0.26, 0.66,
        L.Tabs("Tabs", 0.025, 0.015, 0.95, 0.97,
            ("TabMain", [
                L.Text("lbLive", 0.03, 0.02, 0.94, 0.06),
                Row("Live", 0.09, 3),                                    // Calm Gentle Normal
                Row("LiveB", 0.18, 2),                                   // Lively Dramatic
                L.Text("lbWind", 0.03, 0.29, 0.94, 0.06),
                Row("Wind", 0.36, 2), Row("WindB", 0.45, 2),
                L.Text("lbWindWait", 0.03, 0.525, 0.94, 0.085, wrap: true),   // two lines: it spilled in ru / zh (PZA's Meitou UI 0.3.0 fit check)
                L.Button("Storm", 0.03, 0.62, 0.94, 0.075),
                L.Button("Beads", 0.03, 0.715, 0.94, 0.075),
                L.Button("Reload", 0.03, 0.87, 0.455, 0.075),
                L.Button("CloseBtn", 0.515, 0.87, 0.455, 0.075)]),
            ("TabCape", [
                L.Text("lbCape", 0.03, 0.01, 0.94, 0.05),
                Row("CFeel", 0.065, 2, 0.06), Row("CFeelB", 0.135, 2, 0.06),
                SliderRows(1, 0.21, 0.063, 0.05),
                Row("CapeTog", 0.72, 2, 0.06),
                L.Button("PreSave", 0.03, 0.80, 0.22, 0.06),
                L.Button("Pre0", 0.27, 0.80, 0.22, 0.06), L.Button("Pre1", 0.51, 0.80, 0.22, 0.06), L.Button("Pre2", 0.75, 0.80, 0.22, 0.06),
                L.Text("lbCapeWait", 0.03, 0.88, 0.94, 0.1, wrap: true)]),
            ("TabCoats", [
                L.Text("lbCoats", 0.03, 0.01, 0.94, 0.05),
                L.Button("CoatOn", 0.03, 0.065, 0.293, 0.06), L.Button("CoatOff", 0.353, 0.065, 0.293, 0.06), L.Button("Armour", 0.677, 0.065, 0.293, 0.06),
                Row("CoFeel", 0.14, 3, 0.06),
                SliderRows(2, 0.22, 0.063, 0.05),
                L.Button("Swing", 0.03, 0.605, 0.455, 0.06),
                L.Button("OverPacks", 0.03, 0.675, 0.455, 0.06), L.Button("OverWeapons", 0.515, 0.675, 0.455, 0.06),
                L.Text("lbCoMoving", 0.03, 0.745, 0.94, 0.05),
                L.List("CoMoving", 0.03, 0.795, 0.94, 0.185)]),
            ("TabPacks", [
                L.Text("lbPacks", 0.03, 0.01, 0.94, 0.05),
                L.Button("PackOn", 0.03, 0.065, 0.293, 0.06), L.Button("PackOff", 0.353, 0.065, 0.293, 0.06),
                Row("PkFeel", 0.14, 3, 0.06),
                SliderRows(3, 0.22, 0.063, 0.05),
                Row("Chest", 0.545, 3, 0.06),
                L.Text("lbPackWait", 0.03, 0.61, 0.94, 0.085, wrap: true),
                L.Text("lbPkMoving", 0.03, 0.70, 0.94, 0.05),
                L.List("PkMoving", 0.03, 0.75, 0.94, 0.23)]),
            // one scrolling help page (the user, 2026-11-17: no "More" pages), wrapped in the real font (PZA's Meitou UI 0.3.0)
            L.HelpList("TabHelp", "lstHelp"))));

    static string I(int i) => i.ToString(CultureInfo.InvariantCulture);

    // ---- values ----

    static readonly Dictionary<string, string> s_pending = new(StringComparer.Ordinal);   // slider keys not yet written (throttle)
    static long s_lastSliderT;
    static bool s_preArmed;
    static string s_capeNote = "";
    static List<string> s_coLines = [], s_pkLines = [];
    static long s_movingT;

    static float Value(Slider sl)
    {
        if (s_pending.TryGetValue(sl.Key, out var p) && float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var pv)) return pv;
        if (sl.Key == "CapeWind" && LeafMod.Settings is { } s) return s.CapeWind;
        string? v = null;
        try { v = LeafLive.Effective(sl.Key); } catch { }
        return v is not null && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f)
            ? Math.Clamp(f, sl.Lo, sl.Hi) : sl.Unset;
    }

    static bool Flag(string key, bool unset)
    {
        string? v = null;
        try { v = LeafLive.Effective(key); } catch { }
        return v is null ? unset : v.Trim() is "1" or "true" or "on";
    }

    static int IntKey(string key, int unset)
    {
        string? v = null;
        try { v = LeafLive.Effective(key); } catch { }
        return v is not null && int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : unset;
    }

    public static int Pos(Slider sl, float v) => (int)Math.Round(Math.Clamp((v - sl.Lo) / (sl.Hi - sl.Lo), 0f, 1f) * (Positions - 1));
    public static float FromPos(Slider sl, float pos) =>
        (float)Math.Round(sl.Lo + (sl.Hi - sl.Lo) * Math.Clamp(pos, 0, Positions - 1) / (Positions - 1), sl.Dec);
    static string Fmt(Slider sl, float v) => v.ToString("F" + I(sl.Dec), CultureInfo.InvariantCulture);

    static int Lit(Feel[] feels)
    {
        for (int k = 0; k < feels.Length; k++)
        {
            bool m = true;
            for (int q = 0; q < feels[k].Keys.Length && m; q++)
            {
                var sl = Sliders.First(s => s.Key == feels[k].Keys[q]);
                if (MathF.Abs(Value(sl) - feels[k].Vals[q]) > (sl.Hi - sl.Lo) * 0.004f + 1e-4f) m = false;
            }
            if (m) return k;
        }
        return -1;
    }

    static string Mark(bool on, string text) => on ? "> " + text : text;
    static void Set(string key, object value) => PzaSettings.Set(LeafMod.Group, S, key, value);
    static string OnOff(bool on) => LeafUiText.T(on ? "state.on" : "state.off");

    // ---- setup ----

    public static void Setup()
    {
        Window = new PzaWindow(Id, LayoutXml)
        {
            Minimizable = true,
            Bind = b => Guard.Run(Id, "bind", () => Bind(b)),
            Event = OnEvent,
            LoadPlace = () => new Vector2((float)S.WindowPlaceX, (float)S.WindowPlaceY),
            SavePlace = p => { Set(nameof(LeafSettings.WindowPlaceX), Math.Round((double)p.X, 3)); Set(nameof(LeafSettings.WindowPlaceY), Math.Round((double)p.Y, 3)); },
            OpenChanged = open =>
            {
                if (open) { if (S.Tiny) Set(nameof(LeafSettings.Tiny), false); s_movingT = 0; }
                else FlushSliders(force: true);
                Leaf.Log("LEAF window " + (open ? "opened" : "closed"));
            },
            Minimized = () => { Set(nameof(LeafSettings.Tiny), true); Leaf.Log("LEAF window minimized to the small LEAF button (saved)"); },
        };
        PzaUi.Add(Window);

        Tiny = new PzaTinyButton("leaf")
        {
            Caption = () => "LEAF",
            Visible = () => S.Tiny && !Window.IsOpen,
            Click = () => { Window.Open(); Leaf.Log("LEAF window restored from the small LEAF button"); },
            LoadPlace = () => new Vector2((float)S.TinyPlaceX, (float)S.TinyPlaceY),
            SavePlace = p => { Set(nameof(LeafSettings.TinyPlaceX), Math.Round((double)p.X, 3)); Set(nameof(LeafSettings.TinyPlaceY), Math.Round((double)p.Y, 3)); },
            LoadOpacity = () => S.TinyOpacity,
            SaveOpacity = a => Set(nameof(LeafSettings.TinyOpacity), Math.Round(a, 2)),
            Width = 90,
        };
        PzaUi.Add(Tiny);
    }

    /// <summary>Shift+O (LeafHotkey): open / close; from the small form it opens the full window (PZA UI rules 12).</summary>
    public static void Hotkey()
    {
        if (Window.IsOpen) { Window.Close(); Leaf.Log("LEAF window closed (Shift+O)"); }
        else { Window.Open(); Leaf.Log("LEAF window opened (Shift+O" + (S.Tiny ? ", from the small form" : "") + ")"); }
    }

    // ---- bind (every frame while open) ----

    static void Bind(UiBindings b)
    {
        var s = S;
        var t = LeafUiText.S;
        b.Text["Root"] = t.T("meitou.win.title");
        var (font, _) = CaptionFont(PzaUi.Width, LeafUiText.S.Lang);
        if (font != CaptionFonts[0].Font) PzaWindow.Props(b, CaptionPart, ("FontName", font));
        string[] tabs = ["tab.main", "tab.cape", "tab.coats", "tab.packs", "meitou.tab.help"];
        for (int i = 0; i < tabs.Length; i++) PzaWindow.TabText(b, "Tabs", i, t.T(tabs[i]));

        // Main
        int level = LeafLive.LevelOf(s.Liveliness), wind = LeafLive.WindIndex(s.Wind);
        b.Text["lbLive"] = t.TF("live.label", t.T(LiveKeys[level - 1]));
        string[] liveBtn = ["Live0", "Live1", "Live2", "LiveB0", "LiveB1"];
        for (int i = 0; i < 5; i++) { Btn(b, liveBtn[i], Mark(level == i + 1, t.T(LiveKeys[i])), LiveTips[i]); }
        b.Text["lbWind"] = t.TF("wind.label", t.T(WindKeys[wind]));
        string[] windBtn = ["Wind0", "Wind1", "WindB0", "WindB1"];
        for (int i = 0; i < 4; i++) Btn(b, windBtn[i], Mark(wind == i, t.T(WindKeys[i])), WindTips[i]);
        b.Text["lbWindWait"] = t.T("meitou.wind.wait");   // multiplayer pass (2026-12-13): cloth runs in a joined game too
        Btn(b, "Storm", t.T(s.StormWind ? "storm.on" : "storm.off"), "tip.storm");
        Btn(b, "Beads", t.T(s.Enabled ? "beads.on" : "beads.off"), "tip.beads");
        Btn(b, "Reload", t.T("btn.reload"), "tip.reload");
        Btn(b, "CloseBtn", t.T("btn.close"), "tip.close");

        // Cape
        int cf = Lit(CapeFeels);
        b.Text["lbCape"] = s_preArmed ? t.T("cape.pick_slot") : s_capeNote.Length > 0 ? s_capeNote : t.TF("cape.feel", cf >= 0 ? t.T(CapeFeels[cf].Name) : t.T("cape.feel_own"));
        string[] capeBtn = ["CFeel0", "CFeel1", "CFeelB0", "CFeelB1"];
        for (int i = 0; i < 4; i++) Btn(b, capeBtn[i], Mark(cf == i, t.T(CapeFeels[i].Name)), CapeFeels[i].Tip);
        Btn(b, "CapeTog0", t.T(Flag("CapeWeapons", true) ? "weapons.on" : "weapons.off"), "tip.weapons");   // hand-rigged capes (the plugin's keys)
        Btn(b, "CapeTog1", t.T(Flag("CapePack", false) ? "pack.on" : "pack.off"), "tip.pack");
        Btn(b, "PreSave", Mark(s_preArmed, t.T("preset.save")), "tip.preset_save");
        for (int k = 0; k < NPre; k++) Btn(b, "Pre" + I(k), t.TF(PreSaved(k) ? "preset.slot" : "preset.slot_empty", I(k + 1)), "tip.preset_slot");
        b.Text["lbCapeWait"] = t.T("meitou.cape.wait");

        // Coats
        int co = Lit(CoatFeels);
        b.Text["lbCoats"] = t.TF("coats.label", OnOff(s.AutoCloth), co >= 0 ? t.T(CoatFeels[co].Name) : t.T("feel.own"));
        Btn(b, "CoatOn", Mark(s.AutoCloth, t.T("btn.on")), "tip.coats.on");
        Btn(b, "CoatOff", Mark(!s.AutoCloth, t.T("btn.off")), "tip.coats.off");
        Btn(b, "Armour", t.T(Flag("AutoClothClass", true) ? "armour.on" : "armour.off"), "tip.armour");
        for (int k = 0; k < 3; k++) Btn(b, "CoFeel" + I(k), Mark(co == k, t.T(CoatFeels[k].Name)), CoatFeels[k].Tip);
        Btn(b, "Swing", t.T(IntKey("AutoRigHoldMode", 1) == 1 ? "swing.free" : "swing.firm"), "tip.swing");
        // the plugin's Coats page buttons (LEAF d6c2bac): lit = on; on by default (the user, 2026-11-17)
        Btn(b, "OverPacks", Mark(s.ClothOverPacks, t.T("over.packs")), "tip.over.packs");
        Btn(b, "OverWeapons", Mark(s.ClothOverWeapons, t.T("over.weapons")), "tip.over.weapons");
        b.Text["lbCoMoving"] = t.T("moving.title");

        // Packs
        int pk = Lit(PackFeels);
        b.Text["lbPacks"] = t.TF("packs.label", OnOff(s.PackSway), pk >= 0 ? t.T(PackFeels[pk].Name) : t.T("feel.own"));
        Btn(b, "PackOn", Mark(s.PackSway, t.T("btn.on")), "tip.packs.on");
        Btn(b, "PackOff", Mark(!s.PackSway, t.T("btn.off")), "tip.packs.off");
        for (int k = 0; k < 3; k++) Btn(b, "PkFeel" + I(k), Mark(pk == k, t.T(PackFeels[k].Name)), PackFeels[k].Tip);
        for (int k = 0; k < 3; k++) Btn(b, "Chest" + I(k), Mark(s.ChestSpring && s.ChestPreset == Chests[k].Option, t.T(Chests[k].Name)), Chests[k].Tip);
        b.Text["lbPackWait"] = t.T("meitou.packs.wait");
        b.Text["lbPkMoving"] = t.T("moving.title");

        // sliders (all pages)
        for (int i = 0; i < Sliders.Length; i++)
        {
            var sl = Sliders[i];
            b.Text["lbSl" + I(i)] = t.T(sl.Label) + " " + Fmt(sl, Value(sl));
            PzaWindow.Tooltip(b, "lbSl" + I(i), t.T(sl.Tip));
            PzaWindow.Tooltip(b, "Sl" + I(i), t.T(sl.Tip));
            Btn(b, "Rs" + I(i), t.T("slider.reset"), "tip.reset");
        }

        // Moving now (twice a second)
        long now = Environment.TickCount64;
        if (now - s_movingT > 500) { s_movingT = now; Moving(out s_coLines, out s_pkLines); }
        PzaWindow.Lines(b, "CoMoving", s_coLines);
        PzaWindow.Lines(b, "PkMoving", s_pkLines);

        // help: every page in one scrolling list
        Window.Paragraphs(b, "lstHelp", string.Join("\n\n", HelpPages()));
    }

    /// <summary>The caption part of Kenshi_WindowCXM as Meitou names it (uicheck prints it: "Root@Caption#5").</summary>
    public const string CaptionPart = "Root@Caption#5";

    // The full name (the user, 2026-11-17: "LEAF - Loose Ends Attachment Framework") in pixels per font and locale, measured with
    // mod/tools/title_width.py in Kenshi's own fonts (en / ru / zh / ja). Fonts do not scale with the screen; the caption box does (26% of the
    // screen width minus the close and minimize buttons, 75 px: 424 px at 1920, 258 px at 1280). The largest font whose title fits is used,
    // so the full name is never cut (uicheck checks the box against these widths at 1280, 1600, 1920 and 3840).
    public static readonly (string Font, int En, int Ru, int Zh, int Ja)[] CaptionFonts =
    [
        ("Kenshi_PaintedTextFont_Medium", 412, 322, 381, 338),   // the template's own
        ("Kenshi_PaintedTextFont_Small", 336, 291, 305, 270),
        ("Kenshi_StandardFont_MediumSmall", 239, 239, 257, 224),
        ("Kenshi_StandardFont_Small", 214, 214, 224, 193),
    ];
    public const int CaptionChrome = 75;

    public static (string Font, int Need) CaptionFont(int screenWidth, string lang)
    {
        float box = screenWidth * 0.26f - CaptionChrome;
        foreach (var f in CaptionFonts)
        {
            int need = lang switch { "ru" => f.Ru, "zh" => f.Zh, "ja" => f.Ja, _ => f.En };
            if (need + 4 <= box) return (f.Font, need);
        }
        var last = CaptionFonts[^1];
        return (last.Font, lang switch { "ru" => last.Ru, "zh" => last.Zh, "ja" => last.Ja, _ => last.En });
    }

    static void Btn(UiBindings b, string name, string text, string tipKey)
    {
        PzaWindow.Enable(b, name);
        b.Text[name] = text;
        PzaWindow.Tooltip(b, name, LeafUiText.T(tipKey));
    }

    static string[] HelpPages()
    {
        var t = LeafUiText.S;
        return
        [
            t.T("help.intro") + "\n\n" + t.T("meitou.help.main") + "\n\n" + t.T("meitou.help.clothon") + "\n\n" + t.T("meitou.help.newcapes") + "\n\n" + t.T("meitou.help.spedup") + "\n\n" + t.T("meitou.help.mp"),
            t.T("help.cape") + "\n\n" + t.T("meitou.cape.wait") + "\n\n" + t.T("help.items"),
            t.T("help.coats") + "\n\n" + t.T("meitou.help.colliders"),
            t.T("help.packs"),
            t.T("meitou.help.tips"),
        ];
    }

    /// <summary>The Moving now lines: every LEAF driver (Coats) and every pack-mode driver and chest spring (Packs). Host thread; the counters are
    /// read under the driver's lock only when it is free (a step in flight is never waited for).</summary>
    static void Moving(out List<string> coats, out List<string> packs)
    {
        var t = LeafUiText.S;
        coats = []; packs = [];
        try
        {
            foreach (var c in ClothTable.All().Take(64))
            {
                string worn = c.Seg.Cloth.WornName;
                string line;
                if (c.Off) line = t.TF("meitou.moving.off", c.Id, worn, c.OffWhy);
                else
                {
                    float swing = float.NaN;
                    if (Monitor.TryEnter(c.Lock)) { try { swing = c.Counters().SwingMax; } finally { Monitor.Exit(c.Lock); } }
                    string sw = float.IsFinite(swing) ? swing.ToString("0.00", CultureInfo.InvariantCulture) : "-";
                    line = c.Seg.Cloth.Pack ? t.TF("meitou.moving.tassels", c.Id, worn, sw) : t.TF("moving.cloth", c.Id, worn, "auto-rig", sw);
                }
                (c.Seg.Cloth.Pack ? packs : coats).Add(line);
            }
            int chests = ChestChar.Live;
            if (chests > 0) packs.Add(t.TF("meitou.moving.chest", I(chests), LeafMod.Settings?.ChestPreset ?? ""));
        }
        catch (Exception e) { coats.Add("(" + e.GetType().Name + ")"); }
        if (coats.Count == 0) coats.Add(t.T("moving.none"));
        if (packs.Count == 0) packs.Add(t.T("moving.none.pack"));
    }

    // ---- events ----

    static void OnEvent(MyGuiEvent e)
    {
        string a = e.Action;
        string? what = null;
        string[] liveBtn = ["Live0", "Live1", "Live2", "LiveB0", "LiveB1"];
        string[] windBtn = ["Wind0", "Wind1", "WindB0", "WindB1"];
        string[] capeBtn = ["CFeel0", "CFeel1", "CFeelB0", "CFeelB1"];
        if (Array.IndexOf(liveBtn, a) is var li and >= 0) { Set(nameof(LeafSettings.Liveliness), Strings.LivelinessLevels[li]); what = "liveliness " + Strings.LivelinessLevels[li]; }
        else if (Array.IndexOf(windBtn, a) is var wi and >= 0) { Set(nameof(LeafSettings.Wind), LeafLive.WindPresets[wi]); what = "wind " + LeafLive.WindPresets[wi]; }
        else if (a == "Storm") { Set(nameof(LeafSettings.StormWind), !S.StormWind); what = "storm wind"; }
        else if (a == "Beads") { Set(nameof(LeafSettings.Enabled), !S.Enabled); what = "beads (LEAF on / off)"; }
        else if (a == "Reload") { FlushSliders(force: true); LeafLive.Reload(); what = "reload"; }
        else if (a == "CloseBtn") { Window.Close(); if (S.Tiny) Set(nameof(LeafSettings.Tiny), false); what = "close"; }
        else if (Array.IndexOf(capeBtn, a) is var ci and >= 0) { WriteFeel(CapeFeels[ci], "LEAF"); s_capeNote = ""; what = CapeFeels[ci].Log; }
        else if (a == "CapeTog0") { LeafLive.WriteOwn("cape weapons", "LEAF", ("CapeWeapons", Flag("CapeWeapons", true) ? "0" : "1")); what = "cape weapons"; }
        else if (a == "CapeTog1") { LeafLive.WriteOwn("cape backpack", "LEAF", ("CapePack", Flag("CapePack", false) ? "0" : "1")); what = "cape backpack"; }
        else if (a == "OverPacks") { Set(nameof(LeafSettings.ClothOverPacks), !S.ClothOverPacks); what = "cloth over packs " + (S.ClothOverPacks ? "on" : "off"); }
        else if (a == "OverWeapons") { Set(nameof(LeafSettings.ClothOverWeapons), !S.ClothOverWeapons); what = "cloth over weapons " + (S.ClothOverWeapons ? "on" : "off"); }
        else if (a == "PreSave") { s_preArmed = !s_preArmed; what = s_preArmed ? "presets: save armed" : "presets: save cancelled"; }
        else if (a.StartsWith("Pre", StringComparison.Ordinal) && a.Length == 4 && char.IsDigit(a[3])) what = Preset(a[3] - '0');
        else if (a == "CoatOn" || a == "CoatOff") { Set(nameof(LeafSettings.AutoCloth), a == "CoatOn"); what = a == "CoatOn" ? "auto-cloth on" : "auto-cloth off"; }
        else if (a == "Armour") { LeafLive.WriteOwn("by armour", "LEAF", ("AutoClothClass", Flag("AutoClothClass", true) ? "0" : "1")); what = "auto-cloth by armour class"; }
        else if (a == "Swing") { LeafLive.WriteOwn("swing", "LEAF", ("AutoRigHoldMode", IntKey("AutoRigHoldMode", 1) == 1 ? "0" : "1")); what = "auto-cloth swing (hold rule)"; }
        else if (a.StartsWith("CoFeel", StringComparison.Ordinal)) { var f = CoatFeels[a[^1] - '0']; WriteFeel(f, "LEAF"); what = f.Log; }
        else if (a == "PackOn" || a == "PackOff") { Set(nameof(LeafSettings.PackSway), a == "PackOn"); what = a == "PackOn" ? "pack sway on" : "pack sway off"; }
        else if (a.StartsWith("PkFeel", StringComparison.Ordinal)) { var f = PackFeels[a[^1] - '0']; WriteFeel(f, "LEAF"); what = f.Log; }
        else if (a.StartsWith("Chest", StringComparison.Ordinal) && a.Length == 6)
        {
            var c = Chests[a[5] - '0'];
            if (!S.ChestSpring) Set(nameof(LeafSettings.ChestSpring), true);
            Set(nameof(LeafSettings.ChestPreset), c.Option);
            what = "chest " + c.Option;
        }
        else if (a.StartsWith("Rs", StringComparison.Ordinal) && int.TryParse(a[2..], out var ri) && ri < Sliders.Length)
        { CommitSlider(ri, Sliders[ri].Reset, now: true); Window.SetSlider("Sl" + I(ri), Pos(Sliders[ri], Sliders[ri].Reset)); what = Sliders[ri].Key + " reset"; }
        else if (a == "scroll" && e.Widget.StartsWith("Sl", StringComparison.Ordinal) && int.TryParse(e.Widget[2..], out var si) && si < Sliders.Length)
        { CommitSlider(si, FromPos(Sliders[si], e.Value), now: false); return; }
        if (what is not null) Leaf.Log("LEAF window: " + what);
    }

    static void WriteFeel(Feel f, string section)
    {
        var kv = new (string, string)[f.Keys.Length];
        for (int q = 0; q < f.Keys.Length; q++)
        {
            var sl = Sliders.First(s => s.Key == f.Keys[q]);
            kv[q] = (sl.Key, Fmt(sl, f.Vals[q]));
            s_pending.Remove(sl.Key);
            Window.SetSlider("Sl" + I(Array.IndexOf(Sliders, sl)), Pos(sl, f.Vals[q]));
        }
        LeafLive.WriteOwn(f.Log, section, kv);
    }

    static void CommitSlider(int i, float v, bool now)
    {
        var sl = Sliders[i];
        if (sl.Key == "CapeWind") { Set(nameof(LeafSettings.CapeWind), v); return; }   // the page's "Catches wind"
        s_pending[sl.Key] = Fmt(sl, v);
        s_lastSliderT = Environment.TickCount64;
        if (now) FlushSliders(force: true);
    }

    /// <summary>Writes the slider values a drag left (at most every 250 ms while dragging; at once on release, close or reload).</summary>
    static void FlushSliders(bool force)
    {
        if (s_pending.Count == 0) return;
        if (!force && Environment.TickCount64 - s_lastSliderT < 250) return;
        var kv = s_pending.Select(p => (p.Key, p.Value)).ToArray();
        s_pending.Clear();
        LeafLive.WriteOwn("sliders " + string.Join(", ", kv.Select(x => x.Key + "=" + x.Value)), "LEAF", kv);
    }

    // presets: [CapePreset1..3] in the mod's own LEAF.ini, the plugin's sections and keys
    static string Sec(int k) => "CapePreset" + I(k + 1);
    static bool PreSaved(int k) { try { return LeafLive.Own(Sec(k), "CapeBend") is not null; } catch { return false; } }

    static string Preset(int k)
    {
        if (k < 0 || k >= NPre) return "presets: no slot";
        var cape = Sliders.Where(s => s.Page == 1).ToArray();
        if (s_preArmed)
        {
            s_preArmed = false;
            LeafLive.WriteOwn("preset save", Sec(k), cape.Select(s => (s.Key, Fmt(s, Value(s)))).ToArray());
            return "presets: saved the current cape into " + Sec(k);
        }
        if (!PreSaved(k)) { s_capeNote = LeafUiText.T("cape.empty_slot"); return "presets: empty slot clicked"; }
        var kv = new List<(string, string)>();
        foreach (var s in cape)
            if (LeafLive.Own(Sec(k), s.Key) is { } v && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
            {
                if (s.Key == "CapeWind") Set(nameof(LeafSettings.CapeWind), Math.Clamp(f, s.Lo, s.Hi));
                else kv.Add((s.Key, Fmt(s, Math.Clamp(f, s.Lo, s.Hi))));
                Window.SetSlider("Sl" + I(Array.IndexOf(Sliders, s)), Pos(s, f));
            }
        Set(nameof(LeafSettings.Liveliness), "Normal");   // as the plugin: a preset is the Normal baseline
        LeafLive.WriteOwn("preset load", "LEAF", kv.ToArray());
        s_capeNote = "";
        return "presets: loaded " + Sec(k);
    }

    /// <summary>Once a frame (PzaUi.EachFrame): the throttled slider writes.</summary>
    public static void EachFrame() => FlushSliders(force: false);
}
