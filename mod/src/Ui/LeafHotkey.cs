// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Shift+O: the LEAF window (parity row U4; the plugin's HotkeyReload 'O' with HotkeyModifier Shift, LEAF.cpp HotkeyTick).
// Registered via Meitou 0.33.0+ ModContext.AddKeyAction (rebindable in Meitou's Controls page, skips typing automatically).
using Meitou.Game.Host.Input;
using Meitou.Modding;
using PZA.LEAF.Meitou.Cloth;
using PZA.MeitouUi;

namespace PZA.LEAF.Meitou.Ui;

public static class LeafHotkey
{
    public const Key Letter = Key.O;
    static int s_pressed, s_sashDebugAsked, s_typing, s_logs;

    public static string Register(ModContext context)
    {
        context.AddKeyAction("leaf-window", "LEAF window", _ => OnPressed(), Binding.Of(Letter).With(KeyModifiers.Shift));
        return "registered AddKeyAction 'leaf-window' (Shift+O: the LEAF window)";
    }

    /// <summary>Records one hotkey press (stood down while typing). Public for the offline check.</summary>
    public static void OnPressed()
    {
        if (PzaUi.Typing)
        {
            if (Interlocked.Increment(ref s_typing) <= 5) Leaf.Log("LEAF Shift+O stood down: a text box has the keyboard");
            return;
        }
        Interlocked.Increment(ref s_pressed);
    }

    /// <summary>Console 'leaf sash': the developer's sash overlay, switched on the next frame. No hotkey: Shift+L is PZA's SlowMo's.</summary>
    public static void AskSashDebug() => Interlocked.Increment(ref s_sashDebugAsked);

    /// <summary>Host thread, once a frame: acts on the presses since the last frame (an odd count toggles).</summary>
    public static void EachFrame()
    {
        int n = Interlocked.Exchange(ref s_pressed, 0);
        if (n > 0)
        {
            if (++s_logs <= 20 && n > 1) Leaf.Log("LEAF Shift+O: " + n + " presses in one frame");
            if (n % 2 == 1) LeafWindow.Hotkey();
        }
        int d = Interlocked.Exchange(ref s_sashDebugAsked, 0);
        if (d > 0 && d % 2 == 1) SashDebugOverlay.Toggle();
    }
}
