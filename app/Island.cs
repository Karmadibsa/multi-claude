// L'îlot : une encoche soudée au bord haut de l'écran, avec l'icône et le quota de chaque compte.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MultiClaude
{
    // Silhouette liquide : deux épaules concaves raccordent l'encoche au bord, le dessous ondule quand
    // elle change de taille et se gonfle sous le pointeur, une goutte (le bouton) s'en détache à droite.
    class Notch : FrameworkElement
    {
        public const double Low = 32, High = 56, Shoulder = 12, DropRadius = 15, DropReach = 25;  // au repos, déplié
        public event Action Moved;
        public double Pointer;  // abscisse du pointeur dans l'encoche

        static DependencyProperty Make(string name, double value)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(Notch), new FrameworkPropertyMetadata(value,
                FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => { var notch = (Notch)d; if (notch.Moved != null) notch.Moved(); }));
        }

        public static readonly DependencyProperty SpanProperty = Make("Span", 160), TallProperty = Make("Tall", Low), DripProperty = Make("Drip", 0),
            SplashProperty = Make("Splash", 0), BulgeProperty = Make("Bulge", 0);
        public double Span { get { return (double)GetValue(SpanProperty); } set { SetValue(SpanProperty, value); } }
        public double Tall { get { return (double)GetValue(TallProperty); } }
        public double Drip { get { return (double)GetValue(DripProperty); } }
        // Centre de la goutte, depuis le milieu de l'encoche.
        public double DropCenter { get { return Span / 2 - Shoulder - 16 + (16 + DropReach) * Drip; } }

        public void Wobble()
        {
            if (Motion.Reduced) return;
            BeginAnimation(SplashProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(900)));
        }

        protected override void OnRender(DrawingContext context)
        {
            double left = (ActualWidth - Span) / 2, right = left + Span, s = Shoulder, h = Tall, r = Math.Min(20, h - s);
            double splash = (double)GetValue(SplashProperty), bulge = (double)GetValue(BulgeProperty);
            var turn = SweepDirection.Clockwise;
            var back = SweepDirection.Counterclockwise;
            var body = new StreamGeometry();
            using (var pen = body.Open())
            {
                pen.BeginFigure(new Point(left, 0), true, false);
                pen.ArcTo(new Point(left + s, s), new Size(s, s), 0, false, turn, true, true);
                pen.LineTo(new Point(left + s, h - r), true, true);
                pen.ArcTo(new Point(left + s + r, h), new Size(r, r), 0, false, back, true, true);
                double from = left + s + r, wide = right - s - r - from;
                if (splash > 0 || bulge > 0)
                    for (int k = 1; k < 48; k++)
                    {
                        double u = k / 48.0, x = from + wide * u, near = (x - Pointer) / 34;
                        double wave = 3.2 * splash * splash * Math.Sin(u * Math.PI * 4 + splash * 14) + 4.5 * bulge * Math.Exp(-near * near);
                        pen.LineTo(new Point(x, h + Math.Sin(Math.PI * u) * wave), true, true);
                    }
                pen.LineTo(new Point(right - s - r, h), true, true);
                pen.ArcTo(new Point(right - s, h - r), new Size(r, r), 0, false, back, true, true);
                pen.LineTo(new Point(right - s, s), true, true);
                pen.ArcTo(new Point(right, 0), new Size(s, s), 0, false, turn, true, true);
            }
            Geometry shape = body;
            if (Drip > 0.02) shape = new CombinedGeometry(GeometryCombineMode.Union, body, Droplet((left + right) / 2, right - s, h / 2));
            if (Look.Now.Tint == null) { context.DrawGeometry(Ui.Brush("Ground"), null, shape); return; }
            Brush glass = new SolidColorBrush(Look.Now.Tint.Value);
            if (Behind != null) glass = new ImageBrush(Behind) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, ActualWidth, ActualHeight) };
            context.DrawGeometry(glass, null, shape);
        }

        public ImageSource Behind;  // l'écran flouté, pour le style verre

        // La goutte et le col qui la retient à l'encoche : il s'amincit quand elle s'éloigne, puis se rompt.
        Geometry Droplet(double middle, double wall, double y)
        {
            double x = middle + DropCenter, radius = DropRadius * Math.Min(1, 0.55 + 0.45 * Drip), gap = x - radius - wall;
            var drop = new EllipseGeometry(new Point(x, y), radius, radius);
            if (gap >= 8) return drop;
            double waist = radius * 0.8 * (1 - Math.Max(0, gap) / 8), mid = wall + Math.Max(0, gap) / 2;
            var neck = new StreamGeometry();
            using (var pen = neck.Open())
            {
                pen.BeginFigure(new Point(wall - 2, y - waist - 5), true, true);
                pen.QuadraticBezierTo(new Point(mid, y - waist), new Point(x, y - radius * 0.9), true, true);
                pen.LineTo(new Point(x, y + radius * 0.9), true, true);
                pen.QuadraticBezierTo(new Point(mid, y + waist), new Point(wall - 2, y + waist + 5), true, true);
            }
            return new CombinedGeometry(GeometryCombineMode.Union, drop, neck);
        }
    }

    // L'icône de l'application dans un anneau qui se vide avec le quota. L'anneau ondule quand l'IA travaille.
    class Ring : Grid
    {
        class Arc : FrameworkElement
        {
            const double Radius = 16;
            public static readonly DependencyProperty LevelProperty = Make("Level"), PhaseProperty = Make("Phase"), SwellProperty = Make("Swell");
            public Brush Stroke;

            static DependencyProperty Make(string name)
            {
                return DependencyProperty.Register(name, typeof(double), typeof(Arc),
                    new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
            }

            protected override void OnRender(DrawingContext context)
            {
                double level = (double)GetValue(LevelProperty), phase = (double)GetValue(PhaseProperty), swell = (double)GetValue(SwellProperty);
                var center = new Point(ActualWidth / 2, ActualHeight / 2);
                context.DrawEllipse(null, new Pen(Ui.Brush("Track"), 3), center, Radius, Radius);
                if (level <= 0.2 || Stroke == null) return;
                bool full = level >= 99.5;
                double end = full ? 360 : Math.Max(12, level * 3.6);
                var shape = new StreamGeometry();
                using (var pen = shape.Open())
                {
                    int count = Math.Max(3, (int)(end / 4));
                    for (int k = 0; k <= count; k++)
                    {
                        double angle = end * k / count * Math.PI / 180, radius = Radius + swell * Math.Sin(11 * angle + phase);
                        var point = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
                        if (k == 0) pen.BeginFigure(point, false, full); else pen.LineTo(point, true, true);
                    }
                }
                shape.Freeze();
                context.DrawGeometry(null, new Pen(Stroke, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, shape);
            }
        }

        const double Swell = 1.4;
        readonly Arc arc = new Arc();
        readonly Image icon = new Image { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly ScaleTransform loupe = new ScaleTransform(1, 1);
        bool working;

        public Ring()
        {
            Width = Height = 40;
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            Children.Add(arc);
            Children.Add(icon);
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = loupe;
        }

        public void Magnify(double scale)
        {
            Motion.Run(loupe, ScaleTransform.ScaleXProperty, scale, Motion.Quick);
            Motion.Run(loupe, ScaleTransform.ScaleYProperty, scale, Motion.Quick);
        }

        // left vaut -1 quand le quota n'est pas connu : l'anneau reste vide.
        public void Show(int left, ImageSource image, bool dim)
        {
            Opacity = dim ? 0.55 : 1;
            icon.Source = image;
            arc.Stroke = Ui.Level(Math.Max(0, left));
            arc.InvalidateVisual();
            Motion.Run(arc, Arc.LevelProperty, Math.Max(0, left), 700);
        }

        public void Work(bool busy)
        {
            if (busy == working) return;
            working = busy;
            Motion.Run(arc, Arc.SwellProperty, busy ? Swell : 0, Motion.Slow);  // sans animation : ondulé mais immobile
            if (!busy || Motion.Reduced) { arc.BeginAnimation(Arc.PhaseProperty, null); return; }
            var flow = new DoubleAnimation(0, -2 * Math.PI, TimeSpan.FromMilliseconds(1100)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(flow, 15);  // visible toute la journée : rester économe
            arc.BeginAnimation(Arc.PhaseProperty, flow);
        }
    }

    // Les icônes viennent des applications installées sur ce PC ; aucune n'est copiée dans le projet.
    static class Icons
    {
        static readonly Dictionary<string, ImageSource> known = new Dictionary<string, ImageSource>();

        public static ImageSource Get(string path)
        {
            if (path == "") return null;
            // Les logos blancs existent aussi en version pour fond clair.
            var light = path.Replace("altform-unplated", "altform-lightunplated");
            if (Look.Now.Light && System.IO.File.Exists(light)) path = light;
            ImageSource image;
            if (known.TryGetValue(path, out image)) return image;
            try
            {
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(path))
                        image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                else
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(path);
                    bitmap.EndInit();
                    image = bitmap;
                }
                image.Freeze();
            }
            catch (Exception error)
            {
                // L'application vient peut-être d'être mise à jour : la case reste lisible sans icône.
                if (!(error is System.IO.IOException || error is UnauthorizedAccessException || error is NotSupportedException || error is ArgumentException)) throw;
                return null;
            }
            known[path] = image;
            return image;
        }
    }

    // Tache liquide derrière le compte au premier plan. Ses bords glissent d'un compte à l'autre à des
    // vitesses différentes : elle s'étire, puis se rassemble. Positions comptées en rang de compte.
    class Blob : FrameworkElement
    {
        public static readonly DependencyProperty HeadProperty = Make("Head"), TailProperty = Make("Tail");
        readonly StackPanel chips;
        int at = -1;

        public Blob(StackPanel chips) { this.chips = chips; IsHitTestVisible = false; Opacity = 0; }

        static DependencyProperty Make(string name)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(Blob),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        public void Go(int index)
        {
            if (index == at) return;
            bool jump = at < 0, forward = index > at;
            at = index;
            Motion.Run(this, OpacityProperty, index < 0 ? 0 : 1, Motion.Base);
            if (index < 0) return;
            Motion.Run(this, HeadProperty, index, jump ? 0 : forward ? 480 : 220);
            Motion.Run(this, TailProperty, index, jump ? 0 : forward ? 220 : 480);
        }

        double Edge(double rank, bool end)
        {
            int low = Math.Max(0, Math.Min(chips.Children.Count - 1, (int)Math.Floor(rank))), high = Math.Min(chips.Children.Count - 1, low + 1);
            return Side(low, end) + (Side(high, end) - Side(low, end)) * Math.Max(0, Math.Min(1, rank - low));
        }

        double Side(int index, bool end)
        {
            var chip = (FrameworkElement)chips.Children[index];
            return chip.TranslatePoint(new Point(end ? chip.ActualWidth : 0, 0), chips).X;
        }

        protected override void OnRender(DrawingContext context)
        {
            if (at < 0 || chips.Children.Count == 0) return;
            double from = Edge((double)GetValue(HeadProperty), false), to = Edge((double)GetValue(TailProperty), true);
            double spread = Math.Abs((double)GetValue(HeadProperty) - (double)GetValue(TailProperty));
            double tall = ActualHeight - 6 - 8 * Math.Min(1, spread), round = Math.Min(16, tall / 2);  // en s'étirant, elle s'amincit
            context.DrawRoundedRectangle(Ui.Brush("Spot"), null, new Rect(from, (ActualHeight - tall) / 2, Math.Max(tall, to - from), tall), round, round);
        }
    }

    // Deux mini-barres : 5 h au-dessus, 7 j en dessous. Elles ondulent quand l'IA travaille.
    class Bars : FrameworkElement
    {
        const double Long = 26;
        public static readonly DependencyProperty PhaseProperty = Make("Phase"), SwellProperty = Make("Swell");
        List<int> values = new List<int>();
        bool working;

        public Bars() { Width = Long + 4; Height = 18; }

        static DependencyProperty Make(string name)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(Bars),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        public void Show(List<int> left) { if (left.SequenceEqual(values)) return; values = left; InvalidateVisual(); }

        public void Work(bool busy)
        {
            if (busy == working) return;
            working = busy;
            Motion.Run(this, SwellProperty, busy ? 1.5 : 0, Motion.Slow);  // sans animation : ondulé mais immobile
            if (!busy || Motion.Reduced) { BeginAnimation(PhaseProperty, null); return; }
            var flow = new DoubleAnimation(0, -2 * Math.PI, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(flow, 15);  // visible toute la journée : rester économe
            BeginAnimation(PhaseProperty, flow);
        }

        static Pen Round(Brush brush) { return new Pen(brush, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; }

        protected override void OnRender(DrawingContext context)
        {
            double phase = (double)GetValue(PhaseProperty), swell = (double)GetValue(SwellProperty);
            for (int k = 0; k < Math.Max(1, values.Count); k++)
            {
                double y = values.Count < 2 ? Height / 2 : 4.5 + 9 * k;
                context.DrawLine(Round(Ui.Brush("Track")), new Point(2, y), new Point(2 + Long, y));
                if (k >= values.Count) continue;
                // À zéro, un point rouge reste au départ : une barre vide doit se voir.
                double end = Long * values[k] / 100;
                var line = new StreamGeometry();
                using (var pen = line.Open())
                {
                    pen.BeginFigure(new Point(2, y), false, false);
                    for (double x = 1; x < end; x++) pen.LineTo(new Point(2 + x, y + swell * Math.Min(1, x / 4) * Math.Sin(x * 0.7 + phase)), true, true);
                    pen.LineTo(new Point(2 + Math.Max(0.1, end), y + (end < 1 ? 0 : swell * Math.Min(1, end / 4) * Math.Sin(end * 0.7 + phase))), true, true);
                }
                line.Freeze();
                // Une limite à zéro bloque tout : l'autre s'efface.
                context.PushOpacity(values[k] > 0 && values.Contains(0) ? 0.35 : 1);
                context.DrawGeometry(null, Round(Ui.Level(values[k])), line);
                context.Pop();
            }
        }
    }

    // Au repos : l'icône et les mini-barres, avec une initiale quand il faut distinguer deux comptes ou deux quotas.
    class Brief : StackPanel
    {
        readonly Image icon = new Image { Width = 18, Height = 18 };
        readonly Border flag = new Border
        {
            Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.Brush("Low"), Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, -3, 0),
        };
        readonly StackPanel quotas = new StackPanel { Orientation = Orientation.Horizontal };
        string title = "";
        bool several;

        public Brief()
        {
            Orientation = Orientation.Horizontal;
            Height = Notch.Low - 6;
            Margin = new Thickness(5, 0, 5, 0);
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            var corner = new Grid { Margin = new Thickness(0, 0, 4, 0) };
            corner.Children.Add(icon);
            corner.Children.Add(flag);
            Children.Add(corner);
            Children.Add(quotas);
        }

        public void Show(Dictionary<string, object> account, List<IGrouping<string, Dictionary<string, object>>> families)
        {
            bool running = Ui.Flag(account, "running");
            Opacity = 1;
            icon.Source = Icons.Get(Ui.Str(account, "icon"));
            icon.Opacity = quotas.Opacity = Ui.Str(account, "stale") != "" || !running ? 0.5 : 1;
            flag.Visibility = running && Ui.Int(account, "waiting") > 0 ? Visibility.Visible : Visibility.Collapsed;
            title = Ui.Str(account, "short");
            int count = Math.Max(1, families.Count);
            while (quotas.Children.Count > 2 * count) quotas.Children.RemoveAt(quotas.Children.Count - 1);
            while (quotas.Children.Count < 2 * count)
            {
                var initial = Ui.Text("", 11.5, "Ink", true);
                Depth.Halo(initial);
                quotas.Children.Add(initial);
                quotas.Children.Add(new Bars { VerticalAlignment = VerticalAlignment.Center });
            }
            for (int k = 0; k < count; k++)
            {
                var bars = (Bars)quotas.Children[2 * k + 1];
                bars.Show(families.Count == 0 ? new List<int>() : families[k].Take(2).Select(l => Ui.Int(l, "left")).ToList());
                bars.Work(running && Ui.Int(account, "busy") > 0);
                var letter = (TextBlock)quotas.Children[2 * k];
                letter.Tag = families.Count > 1 ? families[k].Key : null;
                letter.TextTrimming = TextTrimming.None;
                letter.Margin = new Thickness(k == 0 ? 0 : 7, 0, 2, 0);
            }
            Mark(several);
        }

        public void Mark(bool severalAccounts)
        {
            several = severalAccounts;
            foreach (var letter in quotas.Children.OfType<TextBlock>())
            {
                var name = letter.Tag as string ?? (several ? title : "");
                letter.Text = name == "" ? "" : name.Substring(0, 1).ToUpper();
            }
        }
    }

    // Le contenu d'un compte : icône et anneau, puis un petit tableau. Une ligne par limite (5 h, 7 j),
    // avec ce qui reste et le délai avant remise à zéro ; un bloc par quota (Gemini, trait, Claude pour Antigravity).
    class Cell : StackPanel
    {
        const double Tall = 50;
        public readonly Ring Ring = new Ring();
        readonly Grid table = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 0, 0, 1) };

        public Cell()
        {
            Orientation = Orientation.Horizontal;
            for (int k = 0; k < 3; k++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Height = Tall;
            Margin = new Thickness(0, 0, 10, 0);
            Children.Add(Ring);
            Children.Add(table);
            Depth.Halo(table);
        }

        TextBlock Put(string text, int row, int column, double size, string brush, bool bold, double gap)
        {
            while (table.ColumnDefinitions.Count <= column) table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var block = Ui.Text(text, size, brush, bold);
            block.TextTrimming = TextTrimming.None;
            block.Margin = new Thickness(gap, 0, 0, 0);
            Grid.SetRow(block, row);
            Grid.SetColumn(block, column);
            table.Children.Add(block);
            return block;
        }

        public void Show(Dictionary<string, object> account, List<Dictionary<string, object>> limits)
        {
            bool running = Ui.Flag(account, "running"), loading = Ui.Flag(account, "loading");
            var families = limits.GroupBy(l => Ui.Str(l, "group")).ToList();
            // L'anneau suit la limite la plus basse, celle qui arrêtera le travail ; avec plusieurs quotas, le moins entamé.
            int left = families.Count == 0 ? -1 : families.Max(f => f.Min(l => Ui.Int(l, "left")));
            Ring.Show(left, Icons.Get(Ui.Str(account, "icon")), Ui.Str(account, "stale") != "" || !running);
            Ring.Work(running && Ui.Int(account, "busy") > 0);

            table.Children.Clear();
            table.ColumnDefinitions.Clear();
            bool alone = families.Count < 2;
            if (alone)
            {
                bool waiting = running && Ui.Int(account, "waiting") > 0;
                var title = Put(Ui.Str(account, "short") + (waiting ? ", à toi" : ""), 0, 0, 12.5, waiting ? "Low" : "Ink", true, 0);
                title.MaxWidth = 130;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumnSpan(title, 3);
            }
            if (families.Count == 0)
            {
                Put(loading ? "lecture…" : "quota illisible", 1, 0, 11.5, "Muted", false, 0);
                return;
            }
            var rows = limits.Select(l => Ui.Str(l, "label")).Distinct().Take(2).ToList();
            for (int f = 0; f < families.Count; f++)
            {
                int column = 4 * f;  // libellé, reste, délai, puis le trait de séparation
                const double gap = 7;
                for (int row = 0; row < rows.Count; row++) Put(Ui.Pretty(rows[row]), row + 1, column, 11.5, "Muted", false, 0);
                if (!alone)
                {
                    var head = Put(families[f].Key, 0, column, 12.5, "Ink", true, 0);
                    head.HorizontalAlignment = HorizontalAlignment.Left;
                    Grid.SetColumnSpan(head, 3);
                }
                if (f > 0)
                {
                    var rule = new Border { Width = 1.5, Background = Ui.Brush("Edge"), Margin = new Thickness(16, 3, 16, 2) };
                    Grid.SetColumn(rule, column - 1);
                    Grid.SetRowSpan(rule, 3);
                    table.Children.Add(rule);
                }
                bool empty = families[f].Any(l => Ui.Int(l, "left") <= 0);
                foreach (var limit in families[f])
                {
                    int row = rows.IndexOf(Ui.Str(limit, "label")) + 1, value = Ui.Int(limit, "left");
                    if (row == 0) continue;
                    var percent = Put(value + " %", row, column + 1, 11.5, "Ink", true, gap);
                    percent.Foreground = Ui.Level(value);
                    percent.HorizontalAlignment = HorizontalAlignment.Right;
                    var when = Ui.Str(limit, "reset");
                    var reset = Put(when == "" ? "" : "\u21BB " + when, row, column + 2, 11.5, "Ink", false, 6);
                    // Une limite à zéro bloque tout : l'autre ne sert à rien d'ici là, elle s'efface.
                    if (empty && value > 0) percent.Opacity = reset.Opacity = 0.4;
                }
            }
        }
    }

    // Un compte dans l'îlot.
    class Chip : Button
    {
        public readonly string Key;
        public bool Running { get; private set; }
        public readonly Cell Cell = new Cell { Visibility = Visibility.Hidden, Opacity = 0 };
        public readonly Brief Brief = new Brief();
        // L'îlot s'étire autour de la scène ; les deux vues se relaient par un fondu.
        public readonly Canvas Stage = new Canvas { ClipToBounds = true, Height = Notch.Low - 6, Width = 0 };
        double wide = -1;
        bool unfolded;
        readonly string app;
        public string App { get { return app; } }
        string description = "";
        bool highlighted;

        public Chip(string key, Shell shell)
        {
            Key = key;
            app = key.Split('|')[0];
            Style = Ui.Style("Pill");
            Stage.Children.Add(Brief);
            Stage.Children.Add(Cell);
            Content = Stage;
            ToolTipService.SetInitialShowDelay(this, 900);
            ToolTipService.SetBetweenShowDelay(this, 0);
            ToolTipService.SetShowDuration(this, 60000);
            ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            ToolTipService.SetVerticalOffset(this, 8);
            Click += (s, e) => shell.Bar.Press(Key);
            ContextMenu = new ContextMenu();  // reconstruit à chaque ouverture ; répond aussi à la touche Menu
            ContextMenuOpening += (s, e) => { e.Handled = true; shell.Menus.Account(Key, this); };
        }

        void Fade(FrameworkElement view, bool on)
        {
            if (on) view.Visibility = Visibility.Visible;
            Motion.Run(view, OpacityProperty, on ? 1 : 0, on ? Motion.Base : Motion.Quick, null, on ? 60 : 0,
                // Un fondu interrompu signale aussi sa fin : ne cacher la vue que si elle doit encore l'être.
                (s, e) => { if ((view == Cell) != unfolded) view.Visibility = Visibility.Hidden; });
        }

        public void Fold(bool unfold)
        {
            if (unfold != unfolded)
            {
                unfolded = unfold;
                Fade(Cell, unfold);
                Fade(Brief, !unfold);
            }
            var view = unfold ? (FrameworkElement)Cell : Brief;
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double target = Math.Ceiling(view.DesiredSize.Width);
            if (target == wide) return;
            // Rebond seulement en grandissant : en rétrécissant, il donnerait une largeur trop petite.
            var ease = target > wide ? (IEasingFunction)new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } : Motion.Out;
            if (wide < 0) Stage.Width = target; else Motion.Run(Stage, WidthProperty, target, target > wide ? 380 : 300, ease);
            wide = target;
        }

        public void Highlight(bool on)
        {
            if (on == highlighted) return;
            highlighted = on;
            Describe();
        }

        void Describe() { AutomationProperties.SetName(this, (highlighted ? "Au premier plan. " : "") + description); }

        public void Apply(Dictionary<string, object> account)
        {
            Running = Ui.Flag(account, "running");
            var limits = Ui.List(account, "limits").Where(l => Ui.Flag(l, "main")).ToList();
            Cell.Show(account, limits);
            Brief.Show(account, limits.GroupBy(l => Ui.Str(l, "group")).ToList());

            var doing = Ui.Doing(account);
            var stale = Ui.Str(account, "stale");
            var tip = new StringBuilder(Ui.Str(account, "label") + (app == "antigravity" ? "" : app == "codex" ? " (Codex)" : " (Claude)"));
            tip.Append(Running ? ", ouvert" : ", fermé");
            if (doing != "") tip.Append(", " + doing);
            foreach (var limit in limits)
            {
                var reset = Ui.Str(limit, "reset");
                tip.Append("\n" + Ui.Title(limit) + " : " + Ui.Int(limit, "left") + " % restants"
                           + (reset == "" ? "" : ", remis à zéro dans " + reset));
            }
            if (limits.Count == 0 && !Ui.Flag(account, "loading")) tip.Append("\n" + Ui.Str(account, "issue"));
            if (stale != "") tip.Append("\n" + stale);
            ToolTip = tip.ToString();
            description = tip.ToString().Replace("\n", ". ");
            Describe();
        }
    }

    class Island : Window
    {
        const double Room = 72;  // hauteur de fenêtre : l'encoche, son ombre et la loupe
        readonly Shell shell;
        readonly Notch notch = new Notch { Height = Room, VerticalAlignment = VerticalAlignment.Top };
        readonly StackPanel chips = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Grid strip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Height = Notch.Low };
        readonly Blob blob;
        readonly DispatcherTimer folding;
        readonly Button bubble;
        readonly TranslateTransform bubbleShift = new TranslateTransform();
        readonly Dictionary<string, Chip> byKey = new Dictionary<string, Chip>();
        readonly Dictionary<int, string> owners = new Dictionary<int, string>();
        static readonly int Self = Process.GetCurrentProcess().Id;
        Backdrop backdrop;
        IntPtr hwnd;
        int callback, foreground, asked, edge;
        bool registered, fullscreen, ready, unfolded, held;
        double widest;
        string active;
        public bool Reserved { get; private set; }

        public Island(Shell shell)
        {
            this.shell = shell;
            Title = "Multi-Claude";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            ShowActivated = false;
            UseLayoutRounding = true;
            Width = Math.Min(1200, SystemParameters.PrimaryScreenWidth);
            Height = Room;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var shadow = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.5, Color = Colors.Black };
            shadow.Freeze();
            notch.Effect = shadow;
            notch.CacheMode = new BitmapCache();  // l'ombre n'est recalculée que si l'encoche change de largeur
            bubble = new Button
            {
                Style = Ui.Style("Bubble"), Content = "", ToolTip = "Comptes et réglages", RenderTransform = bubbleShift,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Opacity = 0,
            };
            AutomationProperties.SetName(bubble, "Comptes et réglages");
            bubble.Click += (s, e) => shell.Menus.General(bubble);
            notch.Moved += () =>
            {
                Bend();
                bubbleShift.X = notch.DropCenter;
                bubbleShift.Y = (notch.Tall - 30) / 2;
                strip.Height = notch.Tall;
                foreach (var chip in chips.Children.OfType<Chip>()) chip.Stage.Height = notch.Tall - 6;
                bubble.Opacity = Math.Max(0, Math.Min(1, notch.Drip * 2 - 1));
                bubble.IsHitTestVisible = notch.Drip > 0.6;
            };
            blob = new Blob(chips);
            chips.SizeChanged += (s, e) =>
            {
                if (!e.WidthChanged) return;
                notch.Span = Math.Max(110, chips.ActualWidth + 2 * Notch.Shoulder + 10);
                widest = Math.Max(widest, notch.Span);
                blob.InvalidateVisual();
            };
            folding = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Normal, (s, e) => { folding.Stop(); if (!held) clicked = false; Unfold(); }, Dispatcher);
            folding.Stop();
            IsKeyboardFocusWithinChanged += (s, e) => { if (!IsKeyboardFocusWithin && !IsMouseOver) clicked = false; Unfold(); };
            KeyboardNavigation.SetDirectionalNavigation(chips, KeyboardNavigationMode.Cycle);  // flèches entre les comptes
            KeyboardNavigation.SetTabNavigation(chips, KeyboardNavigationMode.Once);

            var layers = new Grid();
            layers.Children.Add(notch);
            layers.Children.Add(bubble);
            strip.Children.Add(blob);
            strip.Children.Add(chips);
            layers.Children.Add(strip);
            Content = layers;

            MouseEnter += (s, e) => { folding.Stop(); Unfold(); if (!Motion.Reduced) Motion.Run(notch, Notch.BulgeProperty, 1, Motion.Base); };
            MouseMove += (s, e) =>
            {
                Magnify(e.GetPosition(chips).X);
                notch.Pointer = e.GetPosition(notch).X;
                if (!Motion.Reduced) notch.InvalidateVisual();
            };
            MouseLeave += (s, e) => { Magnify(double.NaN); Motion.Run(notch, Notch.BulgeProperty, 0, Motion.Slow); folding.Start(); };
            PreviewMouseLeftButtonDown += (s, e) => { pressed = Pointer(); origin = Settings.Center; dragging = false; };
            PreviewMouseMove += Drag;
            PreviewMouseLeftButtonUp += Release;
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                callback = Native.RegisterWindowMessage("MultiClaudeAppBar");
                HwndSource.FromHwnd(hwnd).AddHook(Hook);
                Place(Settings.Reserve);
                if (Look.Now.Tint != null) backdrop = new Backdrop(hwnd, Look.Now.Tint.Value, image => { notch.Behind = image; notch.InvalidateVisual(); });
                Bend();
            };
            StateChanged += (s, e) =>
            {
                if (WindowState != WindowState.Minimized) return;
                WindowState = WindowState.Normal;
                Summon();
            };
            // Clic sur l'icône de la barre des tâches. Windows active aussi l'îlot quand une autre fenêtre se ferme : l'ignorer.
            Activated += (s, e) => { if (ready && Native.PointerOnTaskbar()) Summon(); };
            ContextMenu = new ContextMenu();
            ContextMenuOpening += (s, e) => { e.Handled = true; shell.Menus.General(strip); };
            var slow = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (s, e) => WatchFullscreen(), Dispatcher);
            var quick = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) => WatchForeground(), Dispatcher);
            Closed += (s, e) =>
            {
                slow.Stop();
                quick.Stop();
                folding.Stop();
                if (backdrop != null) backdrop.Stop();
                Release();
            };
        }

        double Scale { get { var source = PresentationSource.FromVisual(this); return source == null ? 1 : source.CompositionTarget.TransformToDevice.M11; } }

        // Au survol, au clavier ou tant qu'un menu est ouvert : la goutte sort (et les noms, en icônes seules).
        void Unfold()
        {
            if (held) return;  // un menu est ouvert : ne pas bouger sous lui
            // Le focus laissé par un clic ne compte pas : l'îlot resterait déplié.
            bool keyboard = IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            var grow = Settings.Grow;
            bool open = grow == "always" || (grow == "hover" && (IsMouseOver || keyboard)) || (grow == "click" && clicked);
            if (open == unfolded) return;
            unfolded = open;
            Fold();
            notch.Wobble();
            Motion.Run(notch, Notch.TallProperty, open ? Notch.High : Notch.Low, open ? 380 : 300,
                open ? (IEasingFunction)new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 } : Motion.Out);
            var ease = open ? (IEasingFunction)new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } : Motion.Soft;
            Motion.Run(notch, Notch.DripProperty, open ? 1 : 0, open ? 520 : 260, ease, open ? 90 : 0);
        }

        // Réglage « au clic » : le premier clic agrandit l'îlot, le suivant passe à la fenêtre du compte.
        bool clicked;
        public void Press(string key)
        {
            if (Settings.Grow != "click" || unfolded) { shell.Show(key); return; }
            clicked = true;
            Unfold();
        }

        // Le menu général, sans passer par la souris.
        public void Summon()
        {
            Activate();
            shell.Menus.General(strip);
        }

        public bool Shows(string key) { return chips.Children.OfType<Chip>().Any(c => c.Key == key); }

        public void Hold(bool on)
        {
            held = on;
            if (!on && !IsMouseOver) clicked = false;
            if (!on && IsKeyboardFocusWithin) Keyboard.ClearFocus();
            Unfold();
        }

        void Fold()
        {
            var all = chips.Children.OfType<Chip>().ToList();
            foreach (var chip in all)
            {
                chip.Brief.Mark(all.Count(c => c.App == chip.App) > 1);
                chip.Fold(unfolded);
            }
        }

        void Bend() { if (backdrop != null) backdrop.Fit(notch.ActualWidth > 0 ? notch.ActualWidth : Width, notch.Span, notch.Tall, notch.DropCenter); }

        void Flow() { blob.Go(chips.Children.OfType<Chip>().ToList().FindIndex(c => c.Key == active)); }

        // Loupe : les cercles grossissent en cloche autour du pointeur.
        void Magnify(double x)
        {
            if (Motion.Reduced || dragging) return;
            foreach (var chip in chips.Children.OfType<Chip>())
            {
                double distance = (x - chip.Cell.TranslatePoint(new Point(20, 20), chips).X) / 50;
                chip.Cell.Ring.Magnify(double.IsNaN(x) ? 1 : 1 + 0.1 * Math.Exp(-distance * distance));
            }
        }

        // --- Place à l'écran
        public void Place(bool reserve)
        {
            Reserved = reserve;
            Settings.Reserve = reserve;
            if (!reserve) { Release(); Settle(Native.WorkArea().Top); return; }
            var data = Bar();
            if (!registered)
            {
                data.uCallbackMessage = callback;
                Native.SHAppBarMessage(Native.ABM_NEW, ref data);
                registered = true;
            }
            int tall = (int)Math.Round((Notch.Low + 4) * Scale);
            data.uEdge = Native.ABE_TOP;
            data.rc.Right = Native.GetSystemMetrics(0);
            data.rc.Bottom = tall;
            Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref data);
            data.rc.Bottom = data.rc.Top + tall;
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
            Settle(data.rc.Top);
        }

        void Settle(int top)
        {
            edge = top;
            double scale = Scale;
            int width = (int)Math.Round(Width * scale), screen = Native.GetSystemMetrics(0);
            int half = (int)Math.Round((widest / 2 + 34) * scale);
            int center = Math.Max(Math.Min(half, screen / 2), Math.Min(Math.Max(screen - half, screen / 2), (int)Math.Round(Settings.Center * screen)));
            Native.SetWindowPos(hwnd, Native.Topmost, center - width / 2, top, width, (int)Math.Round(Room * scale), Native.NoActivate);
        }

        // --- Déplacement le long du bord
        Point pressed;
        double origin;
        bool dragging;

        static Point Pointer()
        {
            Native.POINT point;
            Native.GetCursorPos(out point);
            return new Point(point.X, point.Y);
        }

        void Drag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            double moved = Pointer().X - pressed.X;
            if (!dragging && Math.Abs(moved) < 8 * Scale) return;
            dragging = true;
            if (Mouse.Captured == null) Mouse.Capture(this);  // garder le geste si le pointeur sort de l'îlot
            Settings.Center = Math.Max(0.02, Math.Min(0.98, origin + moved / Native.GetSystemMetrics(0)));
            Settle(edge);
        }

        void Release(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            e.Handled = true;  // un déplacement n'est pas un clic
            if (Mouse.Captured != null) Mouse.Captured.ReleaseMouseCapture();
            Settings.SaveCenter();
        }

        public void Recenter()
        {
            Settings.Center = 0.5;
            Settings.SaveCenter();
            Settle(edge);
        }

        Native.APPBARDATA Bar()
        {
            var data = new Native.APPBARDATA();
            data.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
            data.hWnd = hwnd;
            return data;
        }

        void Release()
        {
            if (!registered) return;
            var data = Bar();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
            registered = false;
        }

        IntPtr Hook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != callback) return IntPtr.Zero;
            if (wParam.ToInt32() == Native.ABN_POSCHANGED && Reserved) Place(true);
            handled = true;
            return IntPtr.Zero;
        }

        // Une vidéo ou un jeu plein écran passe devant l'îlot.
        void WatchFullscreen()
        {
            int state;
            bool on = Native.SHQueryUserNotificationState(out state) == 0 && (state == 2 || state == 3 || state == 4);
            if (on != fullscreen)
            {
                fullscreen = on;
                Opacity = on ? 0 : 1;
                IsHitTestVisible = !on;
                if (backdrop != null) backdrop.Paused = on;
            }
            if (!on && !dragging) Settle(Reserved ? edge : Native.WorkArea().Top);
        }

        // Le compte dont la fenêtre a le focus est mis en avant.
        void WatchForeground()
        {
            if (!ready) return;
            int pid;
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
            if (pid == foreground || pid == 0 || pid == Self) return;  // nos menus : garder le dernier compte
            string key;
            if (!owners.TryGetValue(pid, out key) && IsClient(pid))
            {
                if (pid != asked) { asked = pid; shell.Engine.Send("do", "scan"); }  // fenêtre tout juste ouverte
                return;
            }
            foreground = pid;
            active = key;
            foreach (var chip in byKey.Values) chip.Highlight(chip.Key == key);
            Flow();
        }

        static bool IsClient(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return new[] { "claude", "chatgpt", "antigravity" }.Contains(process.ProcessName.ToLowerInvariant());
            }
            catch (Exception error)
            {
                if (error is ArgumentException || error is InvalidOperationException) return false;
                throw;
            }
        }

        // Position de l'encoche, pour que les boîtes s'ouvrent juste dessous.
        public Rect Bounds()
        {
            Native.RECT rect;
            Native.GetWindowRect(hwnd, out rect);
            double scale = Scale, middle = (rect.Left + rect.Right) / 2.0 / scale;
            return new Rect(middle - notch.Span / 2, rect.Top / scale, notch.Span, Notch.High);
        }

        TextBlock nobody;

        public void Apply(Dictionary<string, object> state)
        {
            foreground = 0;  // réévaluer avec les processus à jour
            owners.Clear();
            var seen = new List<string>();
            foreach (var app in Ui.List(state, "apps"))
                foreach (var account in Ui.List(app, "accounts"))
                {
                    var key = Shell.KeyOf(account);
                    seen.Add(key);
                    Chip chip;
                    if (!byKey.TryGetValue(key, out chip)) { chip = new Chip(key, shell); byKey[key] = chip; }
                    chip.Apply(account);
                    foreach (var pid in (IEnumerable)account["pids"]) owners[Convert.ToInt32(pid)] = key;
                }
            ready = true;
            Unfold();
            var shown = seen.Where(k => { var mode = Settings.BarMode(k); return mode == "always" || (mode == "open" && byKey[k].Running); }).ToList();
            if (chips.Children.Count > 0 && shown.SequenceEqual(chips.Children.OfType<Chip>().Select(c => c.Key))) { Fold(); return; }
            var before = chips.Children.OfType<Chip>().ToList();
            chips.Children.Clear();
            foreach (var key in shown)
            {
                var chip = byKey[key];
                chips.Children.Add(chip);
                if (!before.Contains(chip) && before.Count > 0 && !Motion.Reduced)
                {
                    chip.BeginAnimation(OpacityProperty, null);
                    chip.Opacity = 0;
                    Motion.Run(chip, OpacityProperty, 1, Motion.Slow);
                }
            }
            Fold();
            notch.Wobble();
            Flow();
            if (shown.Count > 0) return;
            if (nobody == null) { nobody = Ui.Text("Aucun compte ouvert", 13, "Muted"); nobody.Margin = new Thickness(14, 0, 14, 0); }
            chips.Children.Add(nobody);
        }
    }
}
