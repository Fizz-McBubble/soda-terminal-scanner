using System.Windows.Forms;
using Soda.Installation;

internal static class InstallerViewportTests
{
    // No form, display handle, installation, registry lookup or real drive input.
    internal static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("setup_viewport_" + name);
        }

        Check(!InstallDetails.NeedsFocus(100, 100) && InstallDetails.NeedsFocus(101, 100), "focus_only_on_overflow");
        Check(InstallDetails.ScrollTarget(Keys.End, 0, 20, 100, 99) is null, "short_skips_navigation");
        int? Target(Keys key, int position = 0) => InstallDetails.ScrollTarget(key, position, 20, 100, 352);
        Check(Target(Keys.Down) == 20 && Target(Keys.Up, 10) == 0, "arrows");
        Check(Target(Keys.PageDown) == 80 && Target(Keys.PageUp, 140) == 60, "page_overlap");
        Check(Target(Keys.End) == 252 && Target(Keys.Home, 200) == 0 && Target(Keys.Down, 252) == 252, "limits");
        Check(Target(Keys.Tab) is null && Target(Keys.Enter) is null && Target(Keys.Escape) is null, "dialog_keys");

        var normal = SetupViewport.Measure(520, 800, 23, 20);
        Check(normal is { Top: 18, StatusTop: 80, MinDetails: 40, MaxDetails: 112, ScrollCard: false }, "normal_unchanged");
        var shortScreen = SetupViewport.Measure(1040, 626, 46, 40);
        Check(!shortScreen.ScrollCard && shortScreen.MaxDetails >= 40 && shortScreen.MaxDetails < 224, "short_screen_fit");
        Check(SetupViewport.Measure(1300, 500, 126, 50).ScrollCard, "very_short_scroll");
        foreach (var scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 2.5f })
        foreach (var available in new[] { 480, 540, 604, 640, 700, 840, 960 })
        foreach (var lines in new[] { 1, 2, 3 })
        {
            int U(int logical) => (int)Math.Round(logical * scale);
            var status = U(23 * lines);
            var view = SetupViewport.Measure(U(520), available, status, U(20));
            var content = view.StatusTop + status + 2 * view.Gap + view.MaxDetails + U(6) + view.LocationGap + U(78);
            var bottom = view.Top + Math.Min(view.CardLimit, content) + view.ActionGap + U(42) + view.Bottom;
            Check(bottom <= available && view.CardLimit > 0, "buttons_visible");
            Check(view.ScrollCard == (content > view.CardLimit), "overflow_has_scroll");
            Check(view.MinDetails >= U(20) && view.MaxDetails >= view.MinDetails, "readable_line");
        }
    }
}
