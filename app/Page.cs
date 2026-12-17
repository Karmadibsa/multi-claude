// La page de réglages : une fenêtre ordinaire, quatre rubriques. Tout s'applique tout de suite, l'îlot sert d'aperçu.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MultiClaude
{
    class SettingsPage : Window
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        static readonly string[] tabs = { "Apparence|", "Îlot|", "Alertes|", "Comptes|" };
        readonly Shell shell;
        string tab, drawn = "";
        ScrollViewer view;

        public SettingsPage(Shell shell, string tab)
        {
            this.shell = shell;
            this.tab = tab;
            Title = "Réglages de Multi-Claude";
            Width = 780;
            Height = 620;
            MinWidth = 700;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SourceInitialized += (s, e) => Frame();
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
            Build();
        }

        public void Go(string next)
        {
            if (next == tab) return;
            tab = next;
            Build();
        }

        // Barre de titre aux couleurs du style (Windows 11 ; ailleurs, seulement claire ou sombre).
        void Frame()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            Func<string, int> paint = key => { var c = ((SolidColorBrush)Ui.Brush(key)).Color; return c.R | c.G << 8 | c.B << 16; };
            int dark = Look.Now.Light ? 0 : 1, back = paint("Surface"), ink = paint("Ink");
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            DwmSetWindowAttribute(handle, 35, ref back, 4);
            DwmSetWindowAttribute(handle, 36, ref ink, 4);
        }

        // Nouvelles couleurs : tout redessiner, au même endroit.
        public void Repaint()
        {
            double at = view == null ? 0 : view.VerticalOffset;
            Frame();
            Build();
            view.ScrollToVerticalOffset(at);
        }

        // L'état des comptes a changé : ne redessiner que si cela se voit, pour ne pas perdre le focus.
        public void Refresh() { if (Seen() != drawn) Repaint(); }

        string Seen()
        {
            if (tab == "Alertes") return (shell.Alerts != null).ToString();
            if (tab != "Comptes") return "";
            return string.Join("\n", shell.Accounts().Select(a => Shell.KeyOf(a) + Ui.Str(a, "label") + Ui.Flag(a, "running") + Ui.Flag(a, "signed_out") + Ui.Str(a, "icon")).ToArray());
        }

        void Build()
        {
            drawn = Seen();
            Background = Ui.Brush("Surface");
            Foreground = Ui.Brush("Ink");
            FontFamily = Ui.Font("Text");
            FontSize = 13;

            var menu = new StackPanel { Width = 170, Margin = new Thickness(12, 12, 0, 12) };
            foreach (var one in tabs)
            {
                var name = one.Split('|')[0];
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = one.Split('|')[1], FontFamily = Ui.Font("Icons"), FontSize = 15, Width = 28, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
                var button = new RadioButton { Content = row, Style = Ui.Style("Tab"), IsChecked = name == tab, GroupName = "tabs" };
                AutomationProperties.SetName(button, name);
                button.Checked += (s, e) => Later(() => Go(name));
                menu.Children.Add(button);
            }

            var body = new StackPanel { Margin = new Thickness(28, 18, 28, 28), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Stretch };
            if (tab == "Apparence") Appearance(body);
            else if (tab == "Îlot") Place(body);
            else if (tab == "Alertes") Warnings(body);
            else People(body);
            view = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

            var page = new DockPanel();
            DockPanel.SetDock(menu, Dock.Left);
            page.Children.Add(menu);
            page.Children.Add(view);
            Content = page;
        }

        void Later(Action act) { Dispatcher.BeginInvoke(act, DispatcherPriority.Background); }

        // --- Rubriques
        void Appearance(Panel body)
        {
            Head(body, "Style", null);
            var looks = new WrapPanel { Margin = new Thickness(-4, 0, 0, 0) };
            foreach (var one in Look.All)
            {
                var look = one;
                var tile = new StackPanel { Width = 92 };
                // Un îlot miniature dans les couleurs du style.
                var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                foreach (var tone in new[] { 1, 0.75, 0.5 })
                    bars.Children.Add(new Border { Width = 14, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(2), Opacity = tone, Background = look.Light ? Brushes.Black : Brushes.White });
                tile.Children.Add(new Border { Height = 30, CornerRadius = new CornerRadius(0, 0, 13, 13), Background = new SolidColorBrush(look.Shade), BorderBrush = Ui.Brush("Edge"), BorderThickness = new Thickness(1), Child = bars });
                tile.Children.Add(new TextBlock { Text = look.Label, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 0) });
                var button = new RadioButton { Content = tile, Style = Ui.Style("Tile"), IsChecked = look == Look.Now, GroupName = "looks" };
                AutomationProperties.SetName(button, look.Label);
                button.Checked += (s, e) => Later(() => shell.Restyle(look.Key));
                looks.Children.Add(button);
            }
            body.Children.Add(looks);

            if (Look.Now.Tint != null)
            {
                Head(body, "Effet de verre", "Plus il est poussé, plus le fond passe à travers. « Liquide » se lit moins bien sur un fond clair.");
                body.Children.Add(Choice(new[] { "Léger", "Moyen", "Poussé", "Liquide" }, Settings.Glass, rank =>
                {
                    bool clear = Depth.Now.Clear;
                    Settings.Glass = rank;
                    if (Depth.Now.Clear == clear) shell.Bar.Reglass();  // mêmes couleurs de texte : seul le verre change
                    else Later(() => shell.Restyle(Look.Now.Key));
                }));
            }

            Head(body, "Animations", SystemParameters.ClientAreaAnimation ? null : "Elles sont coupées dans les réglages de Windows.");
            body.Children.Add(Choice(Motion.Levels, Settings.Motion, rank => { Settings.Motion = rank; Motion.Load(); shell.Bar.Preview(); }));
            Head(body, "Vitesse des animations", null);
            body.Children.Add(Choice(Motion.Speeds, Settings.Speed, rank => { Settings.Speed = rank; Motion.Load(); shell.Bar.Preview(); }));
        }

        void Place(Panel body)
        {
            Head(body, "Agrandir l'îlot", "Un double-clic l'agrandit toujours, quel que soit ce choix.");
            var grows = new[] { "never", "click", "hover", "always" };
            body.Children.Add(Choice(new[] { "Double-clic seul", "Au clic", "Au survol", "Toujours" }, Array.IndexOf(grows, Settings.Grow),
                rank => { Settings.Grow = grows[rank]; shell.Bar.Refold(); }));

            Head(body, "Affichage", null);
            body.Children.Add(Switch("Colorer les comptes selon leur état", "Orange : il a besoin de toi. Vert : il travaille. Sans couleur : il est arrêté.",
                Settings.Tones, on => { Settings.Tones = on; shell.Redraw(); }));
            body.Children.Add(Switch("Afficher le nombre de sessions", null, Settings.Sessions, on => { Settings.Sessions = on; shell.Redraw(); }));

            Head(body, "Place à l'écran", null);
            body.Children.Add(Switch("Réserver sa place en haut de l'écran", "Les fenêtres agrandies s'arrêtent sous l'îlot.", shell.Bar.Reserved, on => shell.Bar.Place(on)));
            body.Children.Add(Switch("Masquer l'îlot en plein écran", null, Settings.HideFullscreen, on => { Settings.HideFullscreen = on; shell.Bar.WatchFullscreen(); }));
            body.Children.Add(Switch("Lancer au démarrage de Windows", null, Settings.AtStartup, on => Settings.AtStartup = on));
            body.Children.Add(Row(Push("Remettre l'îlot au centre", () => shell.Bar.Recenter())));
        }

        void Warnings(Panel body)
        {
            var alerts = shell.Alerts;
            if (alerts == null) { Head(body, "Alertes", "Lecture en cours…"); return; }
            Func<string, string, string, UIElement> rule = (text, note, name) =>
                Switch(text, note, Ui.Flag(alerts, name), on => shell.Engine.Send("do", "alerts", "set", name, "value", on));
            var levels = Menus.Words(alerts, "levels");

            Head(body, "Me prévenir quand", null);
            body.Children.Add(rule("Un quota est bientôt épuisé", null, "low"));
            var steps = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            foreach (var one in new[] { 25, 10, 5 })
            {
                var level = one;
                var box = new CheckBox { Content = level + " %", Style = Ui.Style("Step"), IsChecked = levels.Contains(level.ToString()), Margin = new Thickness(0, 0, 6, 0) };
                AutomationProperties.SetName(box, "Prévenir à " + level + " % restants");
                box.Click += (s, e) => shell.Engine.Send("do", "alerts", "set", "level", "level", level, "value", box.IsChecked == true);
                steps.Children.Add(box);
            }
            body.Children.Add(steps);
            body.Children.Add(rule("Un quota est revenu", null, "back"));
            body.Children.Add(rule("Une session attend ma réponse", "Claude seulement.", "waiting"));
            body.Children.Add(rule("Un travail est terminé", "À partir de 30 secondes de travail.", "done"));
            body.Children.Add(rule("Une connexion a expiré", null, "login"));

            Head(body, "Comment", null);
            body.Children.Add(rule("Aussi dans les notifications Windows", null, "windows"));
            body.Children.Add(rule("Silence la nuit", "De 22 h à 8 h.", "night"));
            body.Children.Add(Switch("Silence pendant 1 heure", null, Ui.Flag(alerts, "quiet"), on => shell.Engine.Send("do", "alerts", "set", "quiet", "value", on)));
            body.Children.Add(Row(Push("Essayer une alerte", () =>
            {
                var first = shell.Accounts().OrderByDescending(a => Ui.Flag(a, "running")).FirstOrDefault();
                if (first != null) shell.Do("alerts", first, "set", "try");
            })));
        }

        void People(Panel body)
        {
            Head(body, "Comptes", "Choisis quand chaque compte apparaît dans l'îlot.");
            var muted = shell.Alerts == null ? new List<string>() : Menus.Words(shell.Alerts, "muted");
            var accounts = shell.Accounts().ToList();
            if (accounts.Count == 0) body.Children.Add(Ui.Text("Lecture en cours…", 13, "Muted"));
            for (int k = 0; k < accounts.Count; k++)
            {
                var account = accounts[k];
                var key = Shell.KeyOf(account);
                var app = Ui.Str(account, "app");
                bool running = Ui.Flag(account, "running"), login = Ui.Str(account, "name") != "" && Ui.Flag(account, "signed_out");

                var top = new DockPanel { Margin = new Thickness(0, k == 0 ? 4 : 14, 0, 0) };
                var acts = new StackPanel { Orientation = Orientation.Horizontal };
                DockPanel.SetDock(acts, Dock.Right);
                acts.Children.Add(Push("Renommer", () => shell.Menus.Rename(shell.Find(key) ?? account), Ui.Str(account, "label")));
                var open = Push(login ? "Se connecter" : running ? "Afficher" : "Ouvrir", () => shell.Show(key), Ui.Str(account, "label"));
                open.Margin = new Thickness(8, 0, 0, 0);
                acts.Children.Add(open);
                top.Children.Add(acts);
                var icon = new Image { Source = Icons.Get(Ui.Str(account, "icon")), Width = 26, Height = 26, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                top.Children.Add(icon);
                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                names.Children.Add(Ui.Text(Ui.Str(account, "label"), 14, "Ink", true));
                names.Children.Add(Ui.Text((app == "codex" ? "Codex, " : app == "antigravity" ? "" : "Claude, ") + (login ? "déconnecté" : running ? "ouvert" : "fermé"), 12, "Muted"));
                top.Children.Add(names);
                body.Children.Add(top);

                var modes = new[] { "open", "always", "never" };
                var second = new DockPanel { Margin = new Thickness(37, 8, 0, 0), LastChildFill = false };
                second.Children.Add(Choice(new[] { "Quand il est ouvert", "Toujours", "Jamais" }, Array.IndexOf(modes, Settings.BarMode(key)),
                    rank => { Settings.SetBarMode(key, modes[rank]); shell.Redraw(); }));
                if (shell.Alerts != null)
                {
                    var bell = Switch("Alertes", null, !muted.Contains(key), on => shell.Engine.Send("do", "alerts", "set", "account", "account", key, "value", on));
                    AutomationProperties.SetName(bell, "Alertes de " + Ui.Str(account, "label"));
                    DockPanel.SetDock(bell, Dock.Right);
                    second.Children.Add(bell);
                }
                body.Children.Add(second);
                if (k < accounts.Count - 1) body.Children.Add(new Border { Height = 1, Background = Ui.Brush("Line"), Margin = new Thickness(0, 14, 0, 0) });
            }

            Head(body, "Ajouter ou supprimer", null);
            var more = new WrapPanel();
            foreach (var button in new[] { Push("Ajouter un compte Claude", () => shell.Menus.Add("claude", "Claude")), Push("Ajouter un compte Codex", () => shell.Menus.Add("codex", "Codex")),
                                           Push("Supprimer (menu complet)", () => shell.Engine.Send("do", "menu")) })
            {
                button.Margin = new Thickness(0, 0, 8, 8);
                more.Children.Add(button);
            }
            body.Children.Add(more);
        }

        // --- Éléments
        static void Head(Panel body, string text, string note)
        {
            var title = Ui.Text(text, 16, "Ink", true);
            title.Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 26, 0, note == null ? 10 : 3);
            AutomationProperties.SetName(title, text);
            body.Children.Add(title);
            if (note == null) return;
            var words = Ui.Text(note, 12.5, "Muted");
            words.TextWrapping = TextWrapping.Wrap;
            words.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(words);
        }

        // Toute la ligne répond au clic.
        static CheckBox Switch(string text, string note, bool on, Action<bool> set)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Ui.Text(text, 13, "Ink"));
            if (note != null)
            {
                var more = Ui.Text(note, 12, "Muted");
                more.TextWrapping = TextWrapping.Wrap;
                words.Children.Add(more);
            }
            var box = new CheckBox { Content = words, Style = Ui.Style("Switch"), IsChecked = on };
            AutomationProperties.SetName(box, text);
            if (note != null) AutomationProperties.SetHelpText(box, note);
            box.Click += (s, e) => set(box.IsChecked == true);
            return box;
        }

        static FrameworkElement Choice(IList<string> names, int current, Action<int> pick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (int k = 0; k < names.Count; k++)
            {
                int rank = k;
                var button = new RadioButton { Content = names[k], Style = Ui.Style("Segment"), IsChecked = k == current };
                AutomationProperties.SetName(button, names[k]);
                button.Checked += (s, e) => pick(rank);
                row.Children.Add(button);
            }
            return new Border { Child = row, Background = Ui.Brush("Raised"), CornerRadius = new CornerRadius(9), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left };
        }

        static Button Push(string text, Action act, string about = null)
        {
            return Ui.Button(text, "Soft", (s, e) => act(), about == null ? text : text + " " + about);
        }

        static FrameworkElement Row(FrameworkElement item)
        {
            item.HorizontalAlignment = HorizontalAlignment.Left;
            item.Margin = new Thickness(0, 12, 0, 0);
            return item;
        }
    }
}
