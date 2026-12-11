using System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Probe
{
    // Each method probes one API candidate. The compile errors (if any) name
    // exactly which APIs are/aren't in the UWP reference assemblies.
    internal static class Probe
    {
        // A: parameterless XamlRoot
        internal static void A() => new XamlRoot();

        // B: XamlRoot(CoreWindow)
        internal static void B() => new XamlRoot(CoreWindow.GetForCurrentThread());

        // C: set XamlRoot.Content
        internal static void C(XamlRoot r)
        {
            r.Content = new Grid();
        }

        // D: ContentControl.Focusable
        internal static void D()
        {
            var cc = new ContentControl();
            cc.Focusable = true;
        }

        // E: TextBox.Focus(FocusState.Programmatic)
        internal static void E()
        {
            var tb = new TextBox();
            tb.Focus(FocusState.Programmatic);
        }

        // F: XamlRoot.IsInputScopeVisible
        internal static void F(XamlRoot r)
        {
            var visible = r.IsInputScopeVisible;
        }

        // G: UIElement.XamlRoot setter
        internal static void G(XamlRoot r, Grid g)
        {
            g.XamlRoot = r;
        }

        // H: new Application().XamlRoot
        internal static void H()
        {
            var app = new Application();
            var root = app.XamlRoot;
        }

        // I: Application.Current.XamlRoot
        internal static void I()
        {
            var root = Application.Current.XamlRoot;
        }

        // J: Grid in CoreWindow content? (CoreWindow has no content; UIElement.Visibility sanity)
        internal static void J()
        {
            var win = CoreWindow.GetForCurrentThread();
            win.Activate();
        }

        // K: UIElement.Focusable on plain UIElement
        internal static void K(UIElement e)
        {
            e.Focusable = true;
        }

        // L: TextBox TextChanged / PreviewKeyDown signatures
        internal static void L(TextBox tb)
        {
            tb.TextChanged += (s, e) => { };
            tb.PreviewKeyDown += (s, e) => { var key = e.Key; };
        }

        // M: Application instance + its XamlRoot
        internal static void M()
        {
            var app = new Application();
            var root = app.XamlRoot;
            var root2 = Application.Current.XamlRoot;
        }

        // N: Popup-hosted XAML tree
        internal static void N()
        {
            var popup = new Windows.UI.Xaml.Controls.Primitives.Popup();
            var tb = new TextBox();
            popup.Child = tb;
            popup.IsOpen = true;
            tb.Focus(FocusState.Programmatic);
        }

        // O: XamlRoot parameterless + IsInputScopeVisible + Window
        internal static void O()
        {
            var r = new XamlRoot();
            var visible = r.IsInputScopeVisible;
            var win = r.Window;
            var bounds = r.Bounds;
        }
    }
}
