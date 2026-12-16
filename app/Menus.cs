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

        static MenuItem Title(string text) { return new MenuItem { Header = text, IsEnabled = false }; }
        static Separator Line() { return new Separator { Style = (Style)Ui.Theme[typeof(Separator)] }; }

        static MenuItem Group(string text, IEnumerable<Control> items)
        {
            var group = new MenuItem { Header = text };
            foreach (var item in items) group.Items.Add(item);
            return group;
        }

        void Show(FrameworkElement anchor, IEnumerable<Control> items)
        {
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
            var items = new List<Control> { Title(label) };
            if (named && Ui.Flag(account, "signed_out")) items.Add(Item("Se connecter…", () => shell.Do("login", account)));
            else items.Add(Item(running ? "Afficher" : "Ouvrir", () => shell.Show(key)));
            if (running) items.Add(Item("Fermer…", () => AskClose(account)));
            items.Add(Item("Renommer…", () => Rename(account)));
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
        public void General(FrameworkElement anchor) { Show(anchor, Everything()); }

        List<Control> Everything()
        {
            var items = new List<Control>();
            // Les comptes absents de l'îlot ne sont accessibles que d'ici.
            foreach (var account in shell.Accounts().Where(a => !Ui.Flag(a, "running") || !shell.Bar.Shows(Shell.KeyOf(a))))
            {
                var one = account;
                var app = Ui.Str(one, "app");
                var verb = Ui.Flag(one, "running") ? "Afficher " : Ui.Flag(one, "signed_out") ? "Connecter " : "Ouvrir ";
                var suffix = app == "antigravity" ? "" : app == "codex" ? " (Codex)" : " (Claude)";
                var state = Ui.Flag(one, "running") ? ", ouvert" : ", fermé";
                items.Add(Group(Ui.Str(one, "label") + suffix + state, new Control[]
                {
                    Item(verb.Trim(), () => shell.Show(Shell.KeyOf(one))),
                    Item("Renommer…", () => Rename(one)),
                    Item("Toujours dans l'îlot", () => { Settings.SetBarMode(Shell.KeyOf(one), Settings.BarMode(Shell.KeyOf(one)) == "always" ? "open" : "always"); shell.Redraw(); },
                        Settings.BarMode(Shell.KeyOf(one)) == "always"),
                }));
            }
            if (items.Count > 0) items.Add(Line());
            items.Add(Item("Ajouter un compte Claude…", () => Add("claude", "Claude")));
            items.Add(Item("Ajouter un compte Codex…", () => Add("codex", "Codex")));
            items.Add(Item("Supprimer un compte (menu complet)…", () => shell.Engine.Send("do", "menu")));
            if (shell.Interrupted) items.Add(Item("Restaurer la connexion interrompue…", () => shell.Engine.Send("do", "menu")));
            items.Add(Line());
            items.Add(Item("Actualiser les quotas", () => shell.Engine.Send("do", "refresh")));

            var grow = Settings.Grow;
            var settings = new List<Control>();
            foreach (var choice in new[] { "click|Agrandir l'îlot au clic", "hover|Agrandir l'îlot au survol", "never|Ne jamais agrandir l'îlot", "always|Garder l'îlot agrandi" })
            {
                var parts = choice.Split('|');
                settings.Add(Item(parts[1], () => { Settings.Grow = parts[0]; shell.Redraw(); }, grow == parts[0]));
            }
            settings.Add(Line());
            settings.Add(Item("Réserver sa place en haut de l'écran", () => shell.Bar.Place(!shell.Bar.Reserved), shell.Bar.Reserved));
            settings.Add(Item("Recentrer l'îlot", shell.Bar.Recenter));
            settings.Add(Item("Lancer au démarrage de Windows", () => Settings.AtStartup = !Settings.AtStartup, Settings.AtStartup));
            items.Add(Group("Style", Look.All.Select(look => (Control)Item(look.Label, () => shell.Restyle(look.Key), look == Look.Now))));
            if (Look.Now.Tint != null)
                items.Add(Group("Effet de verre", Depth.All.Select((depth, rank) => (Control)Item(depth.Label, () => { Settings.Glass = rank; shell.Restyle(Look.Now.Key); }, depth == Depth.Now))));
            items.Add(Group("Réglages", settings));
            items.Add(Line());
            items.Add(Item("Quitter Multi-Claude", shell.Quit));
            return items;
        }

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
        readonly TranslateTransform slide = new TranslateTransform(0, -8);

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
            Motion.Run(slide, TranslateTransform.YProperty, 0, Motion.Base);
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
