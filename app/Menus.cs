// Les actions : deux petits menus, une boîte pour les questions, un message bref pour les résultats.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace MultiClaude
{
    class Menus
    {
        readonly Shell shell;
        ContextMenu shown;

        public Menus(Shell shell) { this.shell = shell; }

        static MenuItem Item(string text, Action act, bool check = false)
        {
            var item = new MenuItem { Header = text, IsChecked = check };
            // Après la fermeture du menu, pour qu'une boîte ouverte par l'action garde le focus.
            if (act != null) item.Click += (s, e) => item.Dispatcher.BeginInvoke(act, DispatcherPriority.Input);
            return item;
        }

        // Un réglage : il s'applique tout de suite et le menu reste ouvert pour en essayer un autre.
        static MenuItem Toggle(string text, bool on, Action<bool> set)
        {
            var item = new MenuItem { Header = text, IsChecked = on, StaysOpenOnClick = true };
            item.Click += (s, e) => { item.IsChecked = !item.IsChecked; set(item.IsChecked); };
            return item;
        }

        // Un choix parmi plusieurs, même principe ; la coche suit le choix.
        static List<Control> Choices(IList<string> names, int current, Action<int> pick)
        {
            var items = names.Select((name, rank) => new MenuItem { Header = name, IsChecked = rank == current, StaysOpenOnClick = true }).ToList();
            for (int k = 0; k < items.Count; k++)
            {
                int rank = k;
                items[k].Click += (s, e) =>
                {
                    if (items[rank].IsChecked) return;
                    for (int j = 0; j < items.Count; j++) items[j].IsChecked = j == rank;
                    pick(rank);
                };
            }
            return items.Cast<Control>().ToList();
        }

        static MenuItem Title(string text) { return new MenuItem { Header = text, IsEnabled = false }; }
        static Separator Line() { return new Separator { Style = (Style)Ui.Theme[typeof(Separator)] }; }

        static MenuItem Group(string text, IEnumerable<Control> items)
        {
            var group = new MenuItem { Header = text };
            foreach (var item in items) group.Items.Add(item);
            return group;
        }

        // En haut du menu : les gestes du quotidien, à un clic.
        MenuItem Quick()
        {
            var row = new UniformGrid { Rows = 1 };
            var turn = new RotateTransform();
            row.Children.Add(Fast("\uE72C", "Actualiser", "Relever les quotas maintenant", turn, () =>
            {
                shell.Engine.Send("do", "refresh");
                turn.BeginAnimation(RotateTransform.AngleProperty, null);
                Motion.Run(turn, RotateTransform.AngleProperty, 360, 700, Motion.Soft);
            }));
            row.Children.Add(Fast("\uE8E3", "Centrer", "Remettre l'îlot au milieu de l'écran", null, () => shell.Bar.Recenter()));
            bool open = shell.Bar.Unfolded;
            row.Children.Add(Fast(open ? "\uE73F" : "\uE740", open ? "Réduire" : "Agrandir", open ? "Revenir à la barre compacte" : "Voir les délais et tous les comptes (ou double-clic sur l'îlot)", null, () =>
            {
                shown.IsOpen = false;  // l'îlot change de hauteur : ne pas passer sous le menu
                shell.Bar.Pin(!open);
            }));
            return new MenuItem { Header = row, Style = Ui.Style("Quick"), StaysOpenOnClick = true };
        }

        static Button Fast(string icon, string text, string tip, Transform turn, Action act)
        {
            var glyph = new TextBlock
            {
                Text = icon, FontFamily = Ui.Font("Icons"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = turn ?? Transform.Identity,
            };
            var label = new TextBlock { Text = text, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
            var stack = new StackPanel { Margin = new Thickness(0, 8, 0, 7) };
            stack.Children.Add(glyph);
            stack.Children.Add(label);
            var button = new Button { Content = stack, Style = Ui.Style("Soft"), Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(2), ToolTip = tip };
            AutomationProperties.SetName(button, text);
            button.Click += (s, e) => { e.Handled = true; act(); };
            return button;
        }

        bool onBubble;

        void Show(FrameworkElement anchor, IEnumerable<Control> items)
        {
            onBubble = anchor == shell.Bar.Bubble;
            if (shown != null) shown.IsOpen = false;
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, VerticalOffset = 8 };
            foreach (var item in items) menu.Items.Add(item);
            menu.Closed += (s, e) => { if (shown == menu) { shown = null; shell.Bar.Hold(false); } };
            shown = menu;
            shell.Bar.Hold(true);
            menu.IsOpen = true;
        }

        // Clic droit sur un compte.
        public void Account(string key, FrameworkElement anchor)
        {
            var account = shell.Find(key);
            if (account == null) return;
            var label = Ui.Str(account, "label");
            bool named = Ui.Str(account, "name") != "", running = Ui.Flag(account, "running");
            var items = new List<Control> { Quick(), Title(label) };
            if (named && Ui.Flag(account, "signed_out")) items.Add(Item("Se connecter…", () => shell.Do("login", account)));
            else items.Add(Item(running ? "Afficher" : "Ouvrir", () => shell.Show(key)));
            if (running) items.Add(Item("Fermer…", () => AskClose(account)));
            items.Add(Item("Renommer…", () => Rename(account)));
            var alerts = shell.Alerts;
            if (alerts != null)
                items.Add(Toggle("Alertes de ce compte", !Words(alerts, "muted").Contains(key), on => shell.Engine.Send("do", "alerts", "set", "account", "account", key, "value", on)));
            if (named) items.Add(Item("Se connecter avec un autre compte…", () => shell.Do("login", account)));
            items.Add(Line());
            var mode = Settings.BarMode(key);
            foreach (var choice in new[] { "open|Dans l'îlot quand il est ouvert", "always|Toujours dans l'îlot", "never|Jamais dans l'îlot" })
            {
                var parts = choice.Split('|');
                items.Add(Item(parts[1], () => { Settings.SetBarMode(key, parts[0]); shell.Redraw(); }, mode == parts[0]));
            }
            items.Add(Line());
            items.Add(Group("Multi-Claude", Everything()));
            Show(anchor, items);
        }

        // Bouton rond, clic droit sur l'îlot, icône de la barre des tâches.
        public void General(FrameworkElement anchor) { Show(anchor, Full()); }

        List<Control> Full() { var items = Everything(); items.Insert(0, Quick()); items.Insert(1, Line()); return items; }

        // L'îlot vient d'être redessiné (nouveau style) : rouvrir le menu là où il était, sur le même sous-menu.
        public void Reopen(string group)
        {
            var menu = Full();
            Show(onBubble ? shell.Bar.Bubble : shell.Bar.Strip, menu);
            var open = menu.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == group);
            if (open != null) shell.Bar.Dispatcher.BeginInvoke(new Action(() => { open.IsSubmenuOpen = true; open.Focus(); }), DispatcherPriority.Loaded);
        }

        List<Control> Everything()
        {
            var items = new List<Control>();
            // Les comptes absents de l'îlot : un clic les ouvre. Le reste de leurs actions est rangé plus bas.
            var others = new List<Control>();
            foreach (var account in shell.Accounts().Where(a => !Ui.Flag(a, "running") || !shell.Bar.Shows(Shell.KeyOf(a))))
            {
                var one = account;
                var app = Ui.Str(one, "app");
                var verb = Ui.Flag(one, "running") ? "Afficher " : Ui.Flag(one, "signed_out") ? "Connecter " : "Ouvrir ";
                var suffix = app == "antigravity" ? "" : app == "codex" ? " (Codex)" : " (Claude)";
                items.Add(Item(verb + Ui.Str(one, "label") + suffix, () => shell.Show(Shell.KeyOf(one))));
                others.Add(Group(Ui.Str(one, "label") + suffix, new Control[]
                {
                    Item("Renommer…", () => Rename(one)),
                    Item("Toujours dans l'îlot", () => { Settings.SetBarMode(Shell.KeyOf(one), Settings.BarMode(Shell.KeyOf(one)) == "always" ? "open" : "always"); shell.Redraw(); },
                        Settings.BarMode(Shell.KeyOf(one)) == "always"),
                }));
            }
            if (items.Count > 0) items.Add(Line());
            items.Add(Item("Ajouter un compte Claude…", () => Add("claude", "Claude")));
            items.Add(Item("Ajouter un compte Codex…", () => Add("codex", "Codex")));
            if (others.Count > 0) items.Add(Group("Comptes hors de l'îlot", others));
            items.Add(Item("Supprimer un compte (menu complet)…", () => shell.Engine.Send("do", "menu")));
            if (shell.Interrupted) items.Add(Item("Restaurer la connexion interrompue…", () => shell.Engine.Send("do", "menu")));
            items.Add(Line());

            var grows = new[] { "never", "click", "hover", "always" };
            var settings = Choices(new[] { "Rester compact : un clic ouvre la fenêtre", "Agrandir l'îlot au clic", "Agrandir l'îlot au survol", "Garder l'îlot agrandi" },
                Array.IndexOf(grows, Settings.Grow), rank => { Settings.Grow = grows[rank]; shell.Bar.Refold(); });
            settings.Add(Line());
            settings.Add(Toggle("Réserver sa place en haut de l'écran", shell.Bar.Reserved, on => shell.Bar.Place(on)));
            settings.Add(Toggle("Lancer au démarrage de Windows", Settings.AtStartup, on => Settings.AtStartup = on));
            settings.Add(Toggle("Afficher le nombre de sessions", Settings.Sessions, on => { Settings.Sessions = on; shell.Redraw(); }));
            settings.Add(Toggle("Masquer l'îlot en plein écran", Settings.HideFullscreen, on => { Settings.HideFullscreen = on; shell.Bar.WatchFullscreen(); }));
            // Les couleurs changent tout l'îlot : il est redessiné, et le menu rouvert au même endroit.
            items.Add(Group("Style", Choices(Look.All.Select(l => l.Label).ToList(), Array.IndexOf(Look.All, Look.Now),
                rank => Later(() => shell.Restyle(Look.All[rank].Key, "Style")))));
            if (Look.Now.Tint != null)
                items.Add(Group("Effet de verre", Choices(Depth.All.Select(d => d.Label).ToList(), Array.IndexOf(Depth.All, Depth.Now), rank =>
                {
                    bool clear = Depth.Now.Clear;
                    Settings.Glass = rank;
                    if (Depth.Now.Clear == clear) shell.Bar.Reglass();  // mêmes couleurs de texte : seul le verre change
                    else Later(() => shell.Restyle(Look.Now.Key, "Effet de verre"));
                })));
            var moves = new List<Control>();
            if (!SystemParameters.ClientAreaAnimation) moves.Add(Title("Coupées dans les réglages de Windows"));
            moves.AddRange(Choices(Motion.Levels, Settings.Motion, rank => { Settings.Motion = rank; Motion.Load(); shell.Bar.Preview(); }));
            moves.Add(Line());
            moves.AddRange(Choices(Motion.Speeds, Settings.Speed, rank => { Settings.Speed = rank; Motion.Load(); shell.Bar.Preview(); }));
            items.Add(Group("Animations", moves));
            if (shell.Alerts != null) items.Add(Group("Alertes", Alerts(shell.Alerts)));
            items.Add(Group("Réglages", settings));
            items.Add(Line());
            items.Add(Item("Quitter Multi-Claude", shell.Quit));
            return items;
        }

        static List<string> Words(Dictionary<string, object> map, string key)
        {
            return ((System.Collections.IEnumerable)map[key]).Cast<object>().Select(v => v.ToString()).ToList();
        }

        // Les règles sont appliquées et gardées par le moteur (alerts.py) ; le menu ne fait que les envoyer.
        List<Control> Alerts(Dictionary<string, object> alerts)
        {
            Func<string, string, Control> rule = (text, name) =>
                Toggle(text, Ui.Flag(alerts, name), on => shell.Engine.Send("do", "alerts", "set", name, "value", on));
            var levels = Words(alerts, "levels");
            var items = new List<Control> { rule("Quota bientôt épuisé", "low") };
            items.Add(Group("Seuils", new[] { 25, 10, 5 }.Select(level => (Control)Toggle(level + " % restants", levels.Contains(level.ToString()),
                on => shell.Engine.Send("do", "alerts", "set", "level", "level", level, "value", on)))));
            items.Add(rule("Quota revenu", "back"));
            items.Add(rule("Une session attend ta réponse", "waiting"));
            items.Add(rule("Un travail est terminé", "done"));
            items.Add(rule("Connexion expirée", "login"));
            items.Add(Line());
            items.Add(rule("Aussi dans les notifications Windows", "windows"));
            items.Add(Toggle("Silence pendant 1 heure", Ui.Flag(alerts, "quiet"), on => shell.Engine.Send("do", "alerts", "set", "quiet", "value", on)));
            items.Add(rule("Silence la nuit, de 22 h à 8 h", "night"));
            items.Add(Line());
            items.Add(Item("Essayer une alerte", () =>
            {
                var first = shell.Accounts().OrderByDescending(a => Ui.Flag(a, "running")).FirstOrDefault();
                if (first != null) shell.Do("alerts", first, "set", "try");
            }));
            return items;
        }

        // Après le clic : le menu peut alors disparaître avec l'ancien îlot.
        static void Later(Action act) { Application.Current.Dispatcher.BeginInvoke(act, DispatcherPriority.Background); }

        // Le nom affiché change tout de suite, compte ouvert ou non ; le dossier du profil ne bouge pas.
        void Rename(Dictionary<string, object> account)
        {
            shell.Ask(new Box("Nom affiché. Vide pour revenir à « " + Ui.Str(account, "original") + " ».", "Enregistrer",
                text => shell.Do("rename", account, "label", text), null, Ui.Str(account, "label")));
        }

        void Add(string app, string display)
        {
            shell.Ask(new Box("Nom du nouveau compte " + display, "Créer",
                text => { if (text.Trim() != "") shell.Engine.Send("do", "new", "app", app, "name", text.Trim()); }, null, ""));
        }

        // Fermer arrête les sessions en cours : toujours demander.
        void AskClose(Dictionary<string, object> account)
        {
            shell.Ask(new Box("Fermer " + Ui.Str(account, "label") + " ? Les sessions en cours dans cette fenêtre s'arrêtent.", "Fermer",
                text => shell.Do("close", account), null));
        }
    }

    // Carte flottante sous l'îlot : socle commun de la boîte et du message.
    class Card : Window
    {
        const double Shadow = 16;
        readonly Border card;
        readonly TranslateTransform slide = new TranslateTransform(0, -14);

        protected Card(double width)
        {
            Title = "Multi-Claude";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            UseLayoutRounding = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            card = new Border
            {
                Background = Ui.Brush("Surface"),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(Shadow), MaxWidth = width,
                Opacity = 0, RenderTransform = slide,
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.45, Color = Colors.Black },
            };
            Content = card;
        }

        protected UIElement Body { set { card.Child = value; } }

        public void Appear(Rect bar)
        {
            Top = bar.Bottom + 8 - Shadow;
            SizeChanged += (s, e) =>
            {
                double screen = SystemParameters.PrimaryScreenWidth;
                Left = Math.Max(-Shadow + 6, Math.Min(screen - ActualWidth + Shadow - 6, bar.Left + bar.Width / 2 - ActualWidth / 2));
            };
            Show();
            Motion.Run(card, OpacityProperty, 1, Motion.Base);
            Motion.Run(slide, TranslateTransform.YProperty, 0, Motion.Long, Motion.Bounce);
        }

        protected void Vanish() { Motion.Run(card, OpacityProperty, 0, Motion.Quick, Motion.Soft, 0, (s, e) => Close()); }
    }

    // Une question : un texte, parfois un champ, et deux boutons. Se fermer sans répondre vaut « Annuler ».
    class Box : Card
    {
        readonly Action<string> accept;
        readonly Action refuse;
        bool answered;

        public Box(string text, string yes, Action<string> accept, Action refuse, string value = null) : base(340)
        {
            this.accept = accept;
            this.refuse = refuse;
            var body = new StackPanel { Width = 306 };
            var words = Ui.Text(text, 13, "Ink");
            words.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(words);
            TextBox field = null;
            if (value != null)
            {
                field = new TextBox { Text = value, MaxLength = 40, Margin = new Thickness(0, 10, 0, 0) };
                AutomationProperties.SetName(field, text);
                body.Children.Add(field);
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var no = Ui.Button("Annuler", "Soft", (s, e) => Answer(false, ""));
            var ok = Ui.Button(yes, "Primary", (s, e) => Answer(true, field == null ? "" : field.Text));
            ok.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(no);
            buttons.Children.Add(ok);
            body.Children.Add(buttons);
            Body = body;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Answer(false, ""); e.Handled = true; }
                else if (e.Key == Key.Enter && field != null && field.IsKeyboardFocused) { Answer(true, field.Text); e.Handled = true; }
            };
            Loaded += (s, e) =>
            {
                Activate();
                if (field != null) { field.Focus(); field.SelectAll(); } else no.Focus();  // Entrée ne ferme rien par accident
            };
            Closed += (s, e) => { if (!answered) { answered = true; if (refuse != null) refuse(); } };
        }

        void Answer(bool yes, string text)
        {
            if (answered) return;
            answered = true;
            if (yes) accept(text); else if (refuse != null) refuse();
            Vanish();
        }

        // La question n'a plus lieu d'être : partir sans répondre.
        public void Withdraw() { if (answered) return; answered = true; Vanish(); }
    }

    // Les alertes : une ligne par événement, un clic passe au compte. Reste affichée tant que la souris est dessus.
    class Notice : Card
    {
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        public readonly List<Dictionary<string, object>> Lines;

        public Notice(List<Dictionary<string, object>> lines, Action<string> open) : base(460)
        {
            Lines = lines;
            ShowActivated = false;
            var body = new StackPanel { Margin = new Thickness(-10, -6, -10, -6) };
            foreach (var one in lines)
            {
                var line = one;
                var kind = Ui.Str(line, "kind");
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
                row.Children.Add(new TextBlock
                {
                    Text = kind == "low" ? "\uE7BA" : kind == "back" ? "\uE72C" : kind == "waiting" ? "\uE8BD" : kind == "login" ? "\uE72E" : "\uE73E",
                    Foreground = Ui.Brush(kind == "low" || kind == "login" ? "Empty" : kind == "waiting" ? "Low" : "Plenty"),
                    FontFamily = Ui.Font("Icons"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                });
                var words = Ui.Text(Ui.Str(line, "text"), 13, "Ink");
                words.TextWrapping = TextWrapping.Wrap;
                words.MaxWidth = 380;
                AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
                row.Children.Add(words);
                var button = new Button { Content = row, Style = Ui.Style("Soft"), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 0, 10, 0) };
                AutomationProperties.SetName(button, Ui.Str(line, "text"));
                button.Click += (s, e) => { Leave(); open(Shell.KeyOf(line)); };
                body.Children.Add(button);
            }
            Body = body;
            timer.Tick += (s, e) => Leave();
            Loaded += (s, e) => timer.Start();
            MouseEnter += (s, e) => timer.Stop();
            MouseLeave += (s, e) => timer.Start();
            MouseRightButtonUp += (s, e) => Leave();
            Closed += (s, e) => timer.Stop();
        }

        void Leave() { timer.Stop(); Vanish(); }
    }

    // Notification Windows : elle passe par une icône dans la zone de notification, présente le temps de l'alerte.
    static class Tray
    {
        static System.Windows.Forms.NotifyIcon icon;
        static Action click;

        public static void Show(string text, Action open)
        {
            click = open;
            if (icon == null)
            {
                icon = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Program.Exe), Text = "Multi-Claude" };
                icon.BalloonTipClicked += (s, e) => { var act = click; Hide(); if (act != null) act(); };
                icon.BalloonTipClosed += (s, e) => Hide();
            }
            icon.Visible = true;
            icon.ShowBalloonTip(8000, "Multi-Claude", text, System.Windows.Forms.ToolTipIcon.None);
        }

        public static void Hide() { if (icon != null) icon.Visible = false; }
    }

    // Un résultat ou une erreur : s'efface tout seul, ou d'un clic. Ne prend jamais le focus.
    class Toast : Card
    {
        readonly DispatcherTimer timer = new DispatcherTimer();

        public Toast(string text, string level) : base(420)
        {
            ShowActivated = false;
            Focusable = false;
            var words = Ui.Text(text, 13, level == "error" ? "Empty" : level == "ok" ? "Plenty" : "Ink");
            words.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            Body = words;
            timer.Interval = TimeSpan.FromSeconds(level == "error" ? 9 : 3.5);
            timer.Tick += (s, e) => { timer.Stop(); Vanish(); };
            Loaded += (s, e) => timer.Start();
            MouseLeftButtonUp += (s, e) => { timer.Stop(); Vanish(); };
            Closed += (s, e) => timer.Stop();
        }
    }
}
