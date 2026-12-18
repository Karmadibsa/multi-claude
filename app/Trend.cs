// L'historique d'un quota : ce qui restait, au fil du temps. Une courbe par limite (5 h, 7 j), coupée à chaque
// remise à zéro et à chaque trou de relevés, pour ne jamais relier deux cycles ni inventer ce qui n'a pas été vu.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace MultiClaude
{
    class Sample { public double Time, Left, Reset; }

    class Trace
    {
        public string Name;  // « 5 h »
        public Color Color;
        public List<Sample> Points = new List<Sample>();

        // Coupé quand le cycle change ou que les relevés manquent plus d'une heure et quart.
        public IEnumerable<List<Sample>> Pieces()
        {
            var piece = new List<Sample>();
            foreach (var point in Points)
            {
                var last = piece.LastOrDefault();
                if (last != null && (point.Time - last.Time > 75 * 60 || Math.Abs(point.Reset - last.Reset) > 120)) { yield return piece; piece = new List<Sample>(); }
                piece.Add(point);
            }
            if (piece.Count > 0) yield return piece;
        }

        // La valeur affichée à cet instant, ou rien s'il tombe dans un trou.
        public Sample At(double time)
        {
            foreach (var piece in Pieces())
                if (time >= piece[0].Time - 60 && time <= piece[piece.Count - 1].Time + 60)
                    return piece.OrderBy(p => Math.Abs(p.Time - time)).First();
            return null;
        }
    }

    class Trend : FrameworkElement
    {
        const double Left = 44, Right = 52, Top = 8, Bottom = 22;
        readonly List<Trace> traces;
        readonly double from, to;
        double pointer = double.NaN;

        public Trend(List<Trace> traces, double from, double to)
        {
            this.traces = traces;
            this.from = from;
            this.to = to;
            Height = 150;
            Focusable = true;
            Cursor = Cursors.Cross;
            FocusVisualStyle = null;
            MouseMove += (s, e) => { pointer = e.GetPosition(this).X; InvalidateVisual(); };
            MouseLeave += (s, e) => { pointer = double.NaN; InvalidateVisual(); };
            // Au clavier, les flèches promènent le repère d'un relevé à l'autre.
            KeyDown += (s, e) =>
            {
                if (e.Key != Key.Left && e.Key != Key.Right) return;
                double step = (ActualWidth - Left - Right) / 48;
                pointer = Math.Max(Left, Math.Min(ActualWidth - Right, (double.IsNaN(pointer) ? ActualWidth - Right : pointer) + (e.Key == Key.Left ? -step : step)));
                InvalidateVisual();
                e.Handled = true;
            };
            LostKeyboardFocus += (s, e) => { pointer = double.NaN; InvalidateVisual(); };
            AutomationProperties.SetName(this, Describe());
        }

        // Le résumé lu par le lecteur d'écran : la dernière valeur et le plus bas de la période.
        string Describe()
        {
            var parts = traces.Where(t => t.Points.Count > 0).Select(t =>
                t.Name + " : " + t.Points.Last().Left + " % restants, au plus bas " + t.Points.Min(p => p.Left) + " %");
            return "Historique. " + string.Join(". ", parts.ToArray());
        }

        double X(double time) { return Left + (time - from) / (to - from) * (ActualWidth - Left - Right); }
        double Y(double left) { return Top + (100 - left) / 100 * (ActualHeight - Top - Bottom); }

        static FormattedText Words(string text, double size, Brush brush, bool strong = false)
        {
            return new FormattedText(text, CultureInfo.GetCultureInfo("fr-FR"), FlowDirection.LeftToRight,
                new Typeface(Ui.Font("Text"), FontStyles.Normal, strong ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, 1.25);
        }

        public static string Clock(double time, bool day)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds((long)time).LocalDateTime;
            return day ? at.ToString("ddd d", CultureInfo.GetCultureInfo("fr-FR")) : at.ToString("H' h 'mm");
        }

        protected override void OnRender(DrawingContext context)
        {
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));  // tout répond au survol
            var line = new Pen(Ui.Brush("Line"), 1);
            var muted = Ui.Brush("Muted");
            foreach (var level in new[] { 0, 50, 100 })
            {
                context.DrawLine(line, new Point(Left, Y(level)), new Point(ActualWidth - Right, Y(level)));
                var label = Words(level + " %", 11, muted);
                context.DrawText(label, new Point(Left - 8 - label.Width, Y(level) - label.Height / 2));
            }
            // Repères de temps : toutes les 6 heures sur une journée, chaque jour sur une semaine.
            bool week = to - from > 2 * 86400;
            double tick = week ? 86400 : 6 * 3600;
            var first = DateTimeOffset.FromUnixTimeSeconds((long)from).LocalDateTime;
            var start = week ? first.Date.AddDays(1) : first.Date.AddHours(Math.Ceiling(first.TimeOfDay.TotalHours / 6) * 6);
            for (double time = new DateTimeOffset(start).ToUnixTimeSeconds(); time < to; time += tick)
            {
                var label = Words(Clock(time, week), 11, muted);
                double x = X(time);
                if (x - label.Width / 2 < Left || x + label.Width / 2 > ActualWidth - Right) continue;
                context.DrawLine(line, new Point(x, ActualHeight - Bottom), new Point(x, ActualHeight - Bottom + 4));
                context.DrawText(label, new Point(x - label.Width / 2, ActualHeight - Bottom + 5));
            }

            var surface = Ui.Brush("Surface");
            var ends = new List<Tuple<double, double, Trace>>();
            foreach (var trace in traces)
            {
                var pen = new Pen(new SolidColorBrush(trace.Color), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                foreach (var piece in trace.Pieces())
                {
                    var shape = new StreamGeometry();
                    using (var draw = shape.Open())
                    {
                        draw.BeginFigure(new Point(X(piece[0].Time), Y(piece[0].Left)), false, false);
                        // Le quota reste à sa valeur jusqu'au relevé suivant : une marche, pas une pente inventée.
                        for (int k = 1; k < piece.Count; k++)
                        {
                            draw.LineTo(new Point(X(piece[k].Time), Y(piece[k - 1].Left)), true, true);
                            draw.LineTo(new Point(X(piece[k].Time), Y(piece[k].Left)), true, true);
                        }
                    }
                    shape.Freeze();
                    context.DrawGeometry(null, pen, shape);
                    if (piece.Count == 1) context.DrawEllipse(pen.Brush, null, new Point(X(piece[0].Time), Y(piece[0].Left)), 2, 2);
                }
                var last = trace.Points.LastOrDefault();
                if (last == null) continue;
                var end = new Point(X(last.Time), Y(last.Left));
                context.DrawEllipse(pen.Brush, new Pen(surface, 2), end, 4.5, 4.5);
                ends.Add(Tuple.Create(end.X, end.Y, trace));
            }
            // La dernière valeur au bout de chaque courbe ; écartées si elles se chevauchent.
            double previous = double.NegativeInfinity;
            foreach (var end in ends.OrderBy(e => e.Item2))
            {
                var label = Words(end.Item3.Points.Last().Left + " %", 11.5, Ui.Brush("Ink"), true);
                double y = Math.Max(end.Item2 - label.Height / 2, previous + 1);
                context.DrawText(label, new Point(end.Item1 + 9, y));
                previous = y + label.Height;
            }
            Crosshair(context, surface);
        }

        void Crosshair(DrawingContext context, Brush surface)
        {
            if (double.IsNaN(pointer) || pointer < Left || pointer > ActualWidth - Right) return;
            double time = from + (pointer - Left) / (ActualWidth - Left - Right) * (to - from);
            context.DrawLine(new Pen(Ui.Brush("Muted"), 1), new Point(pointer, Top), new Point(pointer, ActualHeight - Bottom));
            var rows = new List<Tuple<FormattedText, FormattedText, Color>>();
            foreach (var trace in traces)
            {
                var at = trace.At(time);
                if (at == null) continue;
                rows.Add(Tuple.Create(Words(at.Left + " %", 12, Ui.Brush("Ink"), true), Words(trace.Name, 12, Ui.Brush("Muted")), trace.Color));
                context.DrawEllipse(new SolidColorBrush(trace.Color), new Pen(surface, 2), new Point(X(at.Time), Y(at.Left)), 4, 4);
            }
            var head = Words(Clock(time, false) + (to - from > 2 * 86400 ? ", " + Clock(time, true) : ""), 11.5, Ui.Brush("Muted"));
            double width = Math.Max(head.Width, rows.Count == 0 ? Words("Aucun relevé", 12, Ui.Brush("Muted")).Width : rows.Max(r => 18 + r.Item1.Width + 6 + r.Item2.Width)) + 20;
            double height = 10 + head.Height + 4 + Math.Max(1, rows.Count) * 18 + 6;
            double x = pointer + 12 + width > ActualWidth ? pointer - 12 - width : pointer + 12;
            var box = new Rect(x, Top, width, height);
            context.DrawRoundedRectangle(Ui.Brush("Raised"), new Pen(Ui.Brush("Line"), 1), box, 8, 8);
            context.DrawText(head, new Point(x + 10, Top + 8));
            double y = Top + 12 + head.Height;
            if (rows.Count == 0) context.DrawText(Words("Aucun relevé", 12, Ui.Brush("Muted")), new Point(x + 10, y));
            foreach (var row in rows)
            {
                context.DrawRoundedRectangle(new SolidColorBrush(row.Item3), null, new Rect(x + 10, y + 6, 10, 4), 2, 2);
                context.DrawText(row.Item1, new Point(x + 28, y));
                context.DrawText(row.Item2, new Point(x + 28 + row.Item1.Width + 6, y));
                y += 18;
            }
        }
    }
}
