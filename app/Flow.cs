// Primitives de mouvement partagées par la page, les menus et les messages. Les durées et les courbes viennent
// toutes de Motion (MultiClaude.cs). Une animation part toujours de la valeur affichée : elle peut être
// interrompue ou inversée, et elle ne retarde jamais l'action. Animations coupées : l'état final, tout de suite.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace MultiClaude
{
    static class Flow
    {
        // Déplacement propre à un élément, sans toucher à sa mise en page.
        static TranslateTransform Shift(UIElement item)
        {
            var shift = item.RenderTransform as TranslateTransform;
            if (shift == null || shift.IsFrozen) item.RenderTransform = shift = new TranslateTransform();
            return shift;
        }

        // Une entrée : fondu et court trajet.
        public static void Enter(UIElement item, double x, double y, int delay)
        {
            if (Motion.Reduced) return;
            var shift = Shift(item);
            item.Opacity = 0;
            shift.X = x;
            shift.Y = y;
            Motion.Run(item, UIElement.OpacityProperty, 1, Motion.Base, null, delay);
            if (x != 0) Motion.Run(shift, TranslateTransform.XProperty, 0, Motion.Slow, null, delay);
            if (y != 0) Motion.Run(shift, TranslateTransform.YProperty, 0, Motion.Slow, null, delay);
        }

        // Les blocs d'une rubrique arrivent dans l'ordre de lecture ; les derniers ensemble, pour ne pas faire attendre.
        public static void Cascade(Panel body, double y)
        {
            for (int k = 0; k < body.Children.Count; k++) Enter(body.Children[k], 0, y, Math.Min(k, 6) * Motion.Stagger);
        }

        // L'ancien contenu reste en image par-dessus le nouveau et s'efface : le changement ne coupe pas.
        public static void Dissolve(Grid stage, FrameworkElement old, double y, int ms)
        {
            if (Motion.Reduced || old == null || old.ActualWidth < 1 || old.ActualHeight < 1) return;
            var scale = VisualTreeHelper.GetDescendantBounds(old).IsEmpty ? 0 : Depth.Pixels;
            if (scale == 0) return;
            var shot = new RenderTargetBitmap((int)Math.Ceiling(old.ActualWidth * scale), (int)Math.Ceiling(old.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawRectangle(new VisualBrush(old) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, old.ActualWidth, old.ActualHeight) }, null, new Rect(0, 0, old.ActualWidth, old.ActualHeight));
            shot.Render(visual);
            shot.Freeze();
            for (int k = stage.Children.Count - 1; k > 0; k--) if (stage.Children[k] is Image) stage.Children.RemoveAt(k);  // geste répété : une seule image
            var image = new Image { Source = shot, Width = old.ActualWidth, Height = old.ActualHeight, Stretch = Stretch.Fill, IsHitTestVisible = false,
                                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            stage.Children.Add(image);
            if (y != 0) Motion.Run(Shift(image), TranslateTransform.YProperty, y, ms);
            Motion.Run(image, UIElement.OpacityProperty, 0, ms, Motion.Soft, 0, (s, e) => stage.Children.Remove(image));
        }

        // Un menu se déploie depuis son point d'accroche.
        public static void Unroll(ContextMenu menu)
        {
            if (Motion.Reduced || VisualTreeHelper.GetChildrenCount(menu) == 0) return;
            var card = (FrameworkElement)VisualTreeHelper.GetChild(menu, 0);
            var scale = new ScaleTransform(0.94, 0.86);
            card.RenderTransformOrigin = new Point(0.5, 0);
            card.RenderTransform = scale;
            card.Opacity = 0;
            Motion.Run(card, UIElement.OpacityProperty, 1, Motion.Quick);
            Motion.Run(scale, ScaleTransform.ScaleXProperty, 1, Motion.Slow);
            Motion.Run(scale, ScaleTransform.ScaleYProperty, 1, Motion.Slow);
        }

        // Une ligne s'ajoute : les autres s'écartent au lieu de sauter.
        public static void Open(FrameworkElement line)
        {
            if (Motion.Reduced) return;
            var scale = new ScaleTransform(1, 0);
            line.LayoutTransform = scale;
            line.Opacity = 0;
            Motion.Run(scale, ScaleTransform.ScaleYProperty, 1, Motion.Base);
            Motion.Run(line, UIElement.OpacityProperty, 1, Motion.Base, null, Motion.Quick / 2);
        }

        // Passe d'une couleur à l'autre. Le pinceau appartient à l'élément, jamais au thème.
        public static void Paint(Control item, string key, bool animate)
        {
            var color = ((SolidColorBrush)Ui.Brush(key)).Color;
            var brush = item.Foreground as SolidColorBrush;
            if (brush == null || brush.IsFrozen || !animate || brush == Ui.Brush("Ink") || brush == Ui.Brush("OnPrimary")) { item.Foreground = new SolidColorBrush(color); return; }
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, Motion.Span(Motion.Base)));
        }

        // Interrupteur ou case : les pièces nommées du modèle rejoignent leur place.
        public static void Settle(CheckBox box, bool animate)
        {
            box.ApplyTemplate();
            bool on = box.IsChecked == true;
            int ms = animate ? Motion.Base : 0;
            var fill = box.Template.FindName("On", box) as UIElement;
            var knob = box.Template.FindName("Knob", box) as FrameworkElement;
            var dot = box.Template.FindName("Dot", box) as UIElement;
            var check = box.Template.FindName("Check", box) as FrameworkElement;
            if (fill != null) Motion.Run(fill, UIElement.OpacityProperty, on ? 1 : 0, ms);
            if (dot != null) Motion.Run(dot, UIElement.OpacityProperty, on ? 1 : 0, ms);
            if (knob != null) Motion.Run(Shift(knob), TranslateTransform.XProperty, on ? 18 : 0, animate ? Motion.Long : 0, animate ? Motion.Stretch : null);
            if (check != null)
            {
                Motion.Run(check, FrameworkElement.WidthProperty, on ? 17 : 0, ms);
                Motion.Run(check, UIElement.OpacityProperty, on ? 1 : 0, ms);
                Paint(box, on ? "OnPrimary" : "Ink", animate);
            }
        }
    }

    // Des choix et une seule sélection, qui glisse de l'un à l'autre.
    class Glider : Grid
    {
        readonly Border thumb;
        readonly StackPanel row;
        readonly TranslateTransform shift = new TranslateTransform();
        readonly string lit;
        RadioButton at;

        public Glider(Orientation orientation, string fill, string lit)
        {
            this.lit = lit;
            thumb = new Border { Background = Ui.Brush(fill), CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = shift, Width = 0, Height = 0 };
            row = new StackPanel { Orientation = orientation };
            Children.Add(thumb);
            Children.Add(row);
            Loaded += (s, e) => Move(false);
            row.SizeChanged += (s, e) => Move(false);
        }

        public void Add(RadioButton button, string name, bool on, Action pick)
        {
            AutomationProperties.SetName(button, name);
            button.IsChecked = on;
            Flow.Paint(button, on ? lit : "Ink", false);
            if (on) at = button;
            button.Checked += (s, e) =>
            {
                at = button;
                Flow.Paint(button, lit, true);
                Move(true);
                pick();
            };
            button.Unchecked += (s, e) => Flow.Paint(button, "Ink", true);
            row.Children.Add(button);
        }

        public void Pick(int rank) { ((RadioButton)row.Children[rank]).IsChecked = true; }

        void Move(bool animate)
        {
            if (at == null || at.ActualWidth == 0) return;
            const double ring = 2;  // l'anneau de focus entoure la sélection
            var place = at.TranslatePoint(new Point(ring, ring), this);
            int ms = animate ? Motion.Long : 0;
            var ease = animate ? Motion.Stretch : null;
            Motion.Run(shift, TranslateTransform.XProperty, place.X, ms, ease);
            Motion.Run(shift, TranslateTransform.YProperty, place.Y, ms, ease);
            // Dimensions sans rebond : elles ne doivent jamais passer sous zéro.
            Motion.Run(thumb, WidthProperty, Math.Max(0, at.ActualWidth - 2 * ring), animate ? Motion.Base : 0);
            Motion.Run(thumb, HeightProperty, Math.Max(0, at.ActualHeight - 2 * ring), animate ? Motion.Base : 0);
        }
    }
}
