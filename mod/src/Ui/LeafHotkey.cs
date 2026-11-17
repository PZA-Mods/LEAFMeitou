// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Shift+O: the LEAF window (parity row U4; the plugin's HotkeyReload 'O' with HotkeyModifier Shift, LEAF.cpp HotkeyTick).
//   - A fresh press only (the letter went down this tick with Shift held), never Ctrl / Alt, and never while a text box has the keyboard
//     (PzaUi.Typing: Meitou's own and ours).
//   - O is bound to nothing in Meitou 0.20.1 (InputBindings at ae1a402), and PZA's other Meitou mods use L (SlowMo), V / G / N (Direct
//     Control): no game handler to skip, so there is no GameHotkeys prefix.
//   - Read where SlowMo reads its key: an InputBindings.Resolve(TickInput) postfix (the control tick's keys, also while paused); the press is
//     handed to the host thread, where the window acts on it (PzaUi.EachFrame).
// Every press logs (capped), and so does every press that is stood down for typing.
using HarmonyLib;
using Meitou.Game.Host.Input;
using PZA.LEAF.Meitou.Cloth;
using PZA.MeitouUi;

namespace PZA.LEAF.Meitou.Ui;

public static class LeafHotkey
{
    public const Key Letter = Key.O;
    static int s_pressed, s_typing, s_logs;

    public static string Apply(Harmony h)
    {
        var resolve = AccessTools.Method(typeof(InputBindings), "Resolve", [typeof(TickInput)]);
        if (resolve is null) return "MISSING InputBindings.Resolve(TickInput): no Shift+O (the window still opens from the small button)";
        h.Patch(resolve, postfix: new HarmonyMethod(AccessTools.Method(typeof(LeafHotkey), nameof(ResolvePostfix))));
        return "patched InputBindings.Resolve postfix (Shift+O: the LEAF window)";
    }

    static void ResolvePostfix(TickInput input)
    {
        try { OnInput(input); }
        catch (Exception e) { Leaf.Log(Strings.Format("log.exception", "Shift+O", e.Message, 1)); }
    }

    /// <summary>One control tick's keys. Public for the offline check.</summary>
    public static void OnInput(TickInput input)
    {
        if (!input.WasPressed(Letter)) return;
        bool shift = input.IsDown(Key.LeftShift) || input.IsDown(Key.RightShift);
        bool ctrlAlt = input.IsDown(Key.LeftControl) || input.IsDown(Key.RightControl) || input.IsDown(Key.LeftAlt) || input.IsDown(Key.RightAlt);
        if (!shift || ctrlAlt) return;
        if (PzaUi.Typing)
        {
            if (Interlocked.Increment(ref s_typing) <= 5) Leaf.Log("LEAF Shift+O stood down: a text box has the keyboard");
            return;
        }
        Interlocked.Increment(ref s_pressed);
    }

    /// <summary>Host thread, once a frame: acts on the presses since the last frame (an odd count toggles).</summary>
    public static void EachFrame()
    {
        int n = Interlocked.Exchange(ref s_pressed, 0);
        if (n == 0) return;
        if (++s_logs <= 20 && n > 1) Leaf.Log("LEAF Shift+O: " + n + " presses in one frame");
        if (n % 2 == 1) LeafWindow.Hotkey();
    }
}
