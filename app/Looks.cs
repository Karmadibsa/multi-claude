// Les styles de l'îlot : noir, blanc, ou verre teinté qui floute ce qui passe derrière.
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MultiClaude
{
    class Look
    {
        public string Key, Label;
        public bool Light;
        public Color? Tint;  // seulement pour le verre
        Dictionary<string, string> colors = new Dictionary<string, string>();

        static Look Make(string key, string label, string colors, bool light = false)
        {
            return new Look { Key = key, Label = label, Light = light, colors = colors.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToDictionary(c => c.Split('=')[0], c => c.Split('=')[1]) };
        }

        // Sur du verre, le fond varie : textes et niveaux plus clairs, pour rester lisibles devant une page blanche.
        static Look Glass(string key, string label, byte r, byte g, byte b, string surface)
        {
            var look = Make(key, label, "Ink=#FFFFFF Muted=#E2E2E8 Track=#48FFFFFF Edge=#66FFFFFF Spot=#14FFFFFF Plenty=#8DF5B0 Low=#FFE08A Empty=#FFCBC4 " + surface);
            look.Tint = Color.FromRgb(r, g, b);
            return look;
        }

        public static readonly Look[] All =
        {
            Make("black", "Noir", ""),
            Make("white", "Blanc", "Ground=#FFFFFF Surface=#FFFFFF Raised=#ECECEF Spot=#E9E9ED Line=#DCDCE0 Track=#D6D6DB Edge=#A5A5AD Ink=#1B1B1E Muted=#5A5A62 "
                 + "Focus=#1B1B1E PrimaryFill=#1B1B1E OnPrimary=#FFFFFF Glow=#000000 Plenty=#126B33 Low=#8F5600 Empty=#C42B1C", true),
            Glass("glass", "Verre", 22, 23, 27, "Surface=#1C1D20 Raised=#33353A Line=#3D3F45"),
            Glass("blue", "Verre bleu", 8, 26, 58, "Surface=#131C2C Raised=#25344D Line=#324563"),
            Glass("violet", "Verre violet", 34, 16, 58, "Surface=#1E172C Raised=#372B4E Line=#483A63"),
            Glass("rose", "Verre rose", 54, 14, 34, "Surface=#291721 Raised=#48293A Line=#5C384B"),
            Glass("green", "Verre vert", 8, 38, 30, "Surface=#12211D Raised=#233A34 Line=#304C44"),
        };

        public static Look Now = All[0];

        // Charge le thème avec les couleurs du style choisi, pour l'îlot, les menus et les boîtes.
        public static void Use(string key)
        {
            Now = All.FirstOrDefault(l => l.Key == key) ?? All[0];
            string theme;
            using (var reader = new StreamReader(typeof(Look).Assembly.GetManifestResourceStream("theme.xaml"))) theme = reader.ReadToEnd();
            var colors = new Dictionary<string, string>(Now.colors);
            if (Now.Tint != null && Depth.Now.Clear) { colors["Plenty"] = "#B8FFD0"; colors["Low"] = "#FFEBAE"; colors["Empty"] = "#FFD9D4"; colors["Muted"] = "#FFFFFF"; }
            foreach (var color in colors)
                theme = Regex.Replace(theme, "(<SolidColorBrush x:Key=\"" + color.Key + "\" Color=\")[^\"]+", "${1}" + color.Value);
            var merged = Application.Current.Resources.MergedDictionaries;
            merged.Clear();
            Ui.Theme = (ResourceDictionary)XamlReader.Parse(theme);
            merged.Add(Ui.Theme);
        }
    }

    // Jusqu'où va le verre : flou, clarté maximale sous le texte, part de teinte, courbure et irisation des bords.
    class Depth
    {
        public string Label;
        public int Blur;         // rayon, en points lus
        public double Rim = 16;  // largeur du bord courbé
        public int Small = 2;    // un point lu pour Small x Small pixels
        public double Cap, Fade; // clarté maximale ; plus Fade est petit, plus le fond passe tel quel
        public double Tint, Bend, Prism;
        public bool Clear;       // textes encore plus clairs, sur un halo sombre

        public static double Pixels = Zoom();  // pixels par unité : 1,5 sur un écran réglé à 150 %

        static double Zoom()
        {
            using (var screen = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return screen.DpiX / 96;
        }

        public static void Halo(UIElement text)
        {
            if (Look.Now.Tint == null || !Now.Clear) return;
            text.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
            text.CacheMode = new BitmapCache(Pixels);  // sinon le halo serait redessiné à chaque ondulation voisine
        }

        public static readonly Depth[] All =
        {
            new Depth { Label = "Léger", Blur = 10, Cap = 38, Fade = 90, Tint = 1, Bend = 6, Prism = 0 },
            new Depth { Label = "Moyen", Blur = 9, Cap = 56, Fade = 62, Tint = 0.85, Bend = 14, Prism = 0.06 },
            new Depth { Label = "Poussé", Blur = 8, Cap = 100, Fade = 100, Tint = 0.65, Bend = 24, Prism = 0.14, Clear = true },
            new Depth { Label = "Verre liquide (moins lisible sur fond clair)", Blur = 13, Cap = 125, Fade = 115, Tint = 0.35, Bend = 64, Prism = 0.3, Rim = 25, Small = 1, Clear = true },
        };

        public static Depth Now { get { return All[Math.Max(0, Math.Min(All.Length - 1, Settings.Glass))]; } }
    }

    // Le fond du verre : la bande d'écran derrière l'îlot est lue en petit, floutée, puis courbée près des
    // bords comme à travers une lentille. Lecture rapide quand l'écran bouge, lente quand il est immobile.
    // L'image reste en mémoire, rien n'est enregistré.
    class Backdrop
    {
        const int Quick = 66, Calm = 250, Still = 500;  // millisecondes
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int fw, int fh, int op);

        struct Shape { public double Width, Span, Tall, Drop; }

        readonly IntPtr window;
        readonly Color tint;
        readonly Depth depth = Depth.Now;
        readonly Action<ImageSource> show;
        readonly DispatcherTimer timer;
        readonly double[][] tones = new double[3][];  // par couleur : clarté d'entrée vers clarté adoucie
        byte[] last, soft;
        int wide, tall, quiet, reading, painting;
        volatile bool dirty;
        Shape shape;
        public bool Paused;

        // L'îlot est retiré des captures d'écran, sinon il se refléterait dans son propre verre.
        public Backdrop(IntPtr window, Color tint, Action<ImageSource> show)
        {
            this.window = window;
            this.tint = tint;
            this.show = show;
            var add = new double[] { tint.B, tint.G, tint.R };
            for (int c = 0; c < 3; c++)
                tones[c] = Enumerable.Range(0, 256).Select(v => add[c] * depth.Tint + depth.Cap * (1 - Math.Exp(-v / depth.Fade))).ToArray();
            if (!SetWindowDisplayAffinity(window, 0x11)) return;  // Windows trop ancien : la teinte seule
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(Calm), DispatcherPriority.Background, (s, e) => Read(), Dispatcher.CurrentDispatcher);
            timer.Start();
            Read();
        }

        public void Stop() { if (timer != null) timer.Stop(); }

        // L'îlot change de taille : recourber la dernière image sans relire l'écran.
        public void Fit(double width, double span, double height, double drop)
        {
            shape = new Shape { Width = width, Span = span, Tall = height, Drop = drop };
            if (timer != null) Paint();
        }

        void Read()
        {
            if (Paused || Interlocked.CompareExchange(ref reading, 1, 0) != 0) return;
            Native.RECT at;
            Native.GetWindowRect(window, out at);
            ThreadPool.QueueUserWorkItem(state =>
            {
                bool changed = false;
                try
                {
                    int w = Math.Max(1, (at.Right - at.Left) / depth.Small), h = Math.Max(1, (at.Bottom - at.Top) / depth.Small);
                    var raw = Grab(at, w, h);
                    changed = raw != null && !Same(raw, last);
                    if (changed)
                    {
                        last = raw;
                        var blurred = Smooth(Smooth(raw, w, h, depth.Blur), w, h, depth.Blur);
                        lock (tones) { soft = blurred; wide = w; tall = h; }
                        Paint();
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref reading, 0);
                    quiet = changed ? 0 : quiet + 1;
                    var pace = TimeSpan.FromMilliseconds(quiet < 8 ? Quick : quiet < 30 ? Calm : Still);
                    timer.Dispatcher.BeginInvoke(new Action(() => { if (timer.Interval != pace) timer.Interval = pace; }));
                }
            });
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        void Paint()
        {
            dirty = true;
            if (Interlocked.CompareExchange(ref painting, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(state =>
            {
                try
                {
                    while (dirty)
                    {
                        dirty = false;
                        byte[] from;
                        int w, h;
                        lock (tones) { from = soft; w = wide; h = tall; }
                        var now = shape;
                        if (from == null || now.Width <= 0) return;
                        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, Bend(from, w, h, now), w * 4);
                        image.Freeze();
                        timer.Dispatcher.BeginInvoke(new Action(() => show(image)), DispatcherPriority.Render);
                    }
                }
                finally { Interlocked.Exchange(ref painting, 0); }
            });
        }

        static byte[] Grab(Native.RECT at, int wide, int tall)
        {
            using (var bitmap = new System.Drawing.Bitmap(wide, tall, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                bool ok;
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                {
                    IntPtr to = graphics.GetHdc(), from = GetDC(IntPtr.Zero);
                    SetStretchBltMode(to, wide == at.Right - at.Left ? 3 : 4);  // simple copie en pleine résolution
                    ok = StretchBlt(to, 0, 0, wide, tall, from, at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top, 0x00CC0020);
                    ReleaseDC(IntPtr.Zero, from);
                    graphics.ReleaseHdc(to);
                }
                if (!ok) return null;  // écran verrouillé
                var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, wide, tall), ImageLockMode.ReadOnly, bitmap.PixelFormat);
                var bytes = new byte[wide * tall * 4];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                bitmap.UnlockBits(data);
                return bytes;
            }
        }

        // Flou en deux passes, une par axe, au coût indépendant du rayon.
        static byte[] Smooth(byte[] from, int wide, int tall, int radius)
        {
            return Slide(Slide(from, wide, tall, 4, wide * 4, radius), tall, wide, wide * 4, 4, radius);
        }

        static byte[] Slide(byte[] from, int length, int lines, int step, int jump, int radius)
        {
            var to = new byte[from.Length];
            int size = 2 * radius + 1;
            for (int line = 0; line < lines; line++)
                for (int c = 0; c < 3; c++)
                {
                    int start = line * jump + c, end = start + (length - 1) * step, sum = 0;
                    for (int k = -radius; k <= radius; k++) sum += from[Math.Max(start, Math.Min(end, start + k * step))];
                    for (int k = 0; k < length; k++)
                    {
                        int at = start + k * step;
                        to[at] = (byte)(sum / size);
                        sum += from[Math.Min(end, at + (radius + 1) * step)] - from[Math.Max(start, at - radius * step)];
                    }
                }
            return to;
        }

        // Un bord bombé, comme celui d'une goutte : la pente, forte au bord et nulle au centre, dévie le regard
        // vers l'intérieur selon la loi de la réfraction (indice 1,5). Table de 0 (bord) à 1 (début du plat).
        static readonly double[] lens = Enumerable.Range(0, 257).Select(k =>
        {
            double t = Math.Max(0.004, k / 256.0), flat = 1 - t, dome = Math.Pow(1 - flat * flat * flat * flat, 0.25);
            double slope = flat * flat * flat / (dome * dome * dome), angle = Math.Atan(slope);
            return dome * Math.Tan(angle - Math.Asin(Math.Sin(angle) / 1.5)) * 1.5;
        }).ToArray();

        // Plus un point est près du bord, plus il montre ce qui se trouve vers l'intérieur. La clarté est
        // plafonnée sous le texte et se libère au bord, où rien n'est à lire.
        byte[] Bend(byte[] from, int wide, int tall, Shape now)
        {
            var to = new byte[from.Length];
            double unit = now.Width / wide, half = now.Span / 2 - Notch.Shoulder, round = Math.Min(20, now.Tall - Notch.Shoulder);
            double rim = Math.Min(depth.Rim, now.Tall * 0.45), strong = Math.Min(1, depth.Bend / 24);
            double bend = depth.Bend * Math.Min(1, now.Tall / Notch.High);
            int first = (int)((now.Width / 2 - now.Span / 2 - 3) / unit), end = (int)((now.Width / 2 + Math.Max(now.Span / 2, now.Drop + Notch.DropRadius) + 4) / unit);
            int bottom = Math.Min(tall, (int)((now.Tall + 6) / unit) + 1);
            first = Math.Max(0, first);
            end = Math.Min(wide, end);
            System.Threading.Tasks.Parallel.For(0, bottom, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, y =>
            {
                for (int x = first; x < end; x++)
                {
                    double px = (x + 0.5) * unit - now.Width / 2, py = (y + 0.5) * unit, nx, ny, inside, edge = rim;
                    if (Math.Abs(px) > now.Span / 2 + 2)
                    {
                        double dx = px - now.Drop, dy = py - now.Tall / 2, far = Math.Sqrt(dx * dx + dy * dy);
                        if (far > Notch.DropRadius + 3) continue;
                        inside = Notch.DropRadius - far;
                        edge = Math.Min(rim, 12);
                        nx = far < 0.01 ? 0 : dx / far;
                        ny = far < 0.01 ? 0 : dy / far;
                    }
                    else
                    {
                        // Distance au bord d'un rectangle aux coins bas arrondis ; le haut est soudé à l'écran.
                        double ax = Math.Abs(px) - (half - round), ay = py - (now.Tall - round), side = px < 0 ? -1 : 1;
                        if (ax > 0 && ay > 0)
                        {
                            double far = Math.Sqrt(ax * ax + ay * ay);
                            inside = round - far;
                            nx = side * ax / far;
                            ny = ay / far;
                        }
                        else if (ax > ay) { inside = round - ax; nx = side; ny = 0; }
                        else { inside = round - ay; nx = 0; ny = 1; }
                    }
                    double at = Math.Max(0, Math.Min(1, inside / edge));
                    double pull = lens[(int)(at * 256)] * bend, rise = Math.Min(1, py / 14);
                    double open = Math.Max(0, 1 - inside / (edge * 0.5));
                    open = open * open * rise * strong * 0.75;
                    // Un trait de lumière net sur l'arête, plus vif face à la lumière (haut gauche) et à l'opposé, puis une ombre fine.
                    double facing = Math.Abs(nx * 0.6 + ny * 0.8), line = Math.Max(0, 1 - Math.Abs(inside - 0.9) / 1.3), soft = Math.Max(0, 1 - inside / 7);
                    double shine = rise * (150 * strong * line * (0.25 + 0.75 * facing) + 55 * soft * soft * (0.3 + 0.7 * facing));
                    double shade = 1 - 0.22 * strong * rise * Math.Max(0, 1 - Math.Abs(inside - 4) / 3);
                    for (int c = 0; c < 3; c++)
                    {
                        double shift = pull * (1 + (c - 1) * depth.Prism) / unit;
                        double vivid = Sample(from, wide, tall, x - nx * shift, y - ny * shift, c);
                        double value = tones[c][(int)vivid];
                        to[(y * wide + x) * 4 + c] = (byte)Math.Min(255, (value + (vivid - value) * open) * shade + shine);
                    }
                }
            });
            return to;
        }

        // Couleur ravivée entre quatre points voisins : sans ce mélange, la courbure ferait des marches.
        static double Sample(byte[] from, int wide, int tall, double x, double y, int c)
        {
            x = Math.Max(0, Math.Min(wide - 1.001, x));
            y = Math.Max(0, Math.Min(tall - 1.001, y));
            int ix = (int)x, iy = (int)y, at = (iy * wide + ix) * 4, right = wide > 1 ? 4 : 0, down = tall > 1 ? wide * 4 : 0;
            double fx = x - ix, fy = y - iy, a = (1 - fx) * (1 - fy), b = fx * (1 - fy), d = (1 - fx) * fy, e = fx * fy;
            double blue = a * from[at] + b * from[at + right] + d * from[at + down] + e * from[at + right + down];
            at++;
            double green = a * from[at] + b * from[at + right] + d * from[at + down] + e * from[at + right + down];
            at++;
            double red = a * from[at] + b * from[at + right] + d * from[at + down] + e * from[at + right + down];
            double gray = 0.11 * blue + 0.59 * green + 0.3 * red;
            return Math.Max(0, Math.Min(255, gray + ((c == 0 ? blue : c == 1 ? green : red) - gray) * 1.5));
        }
    }
}
