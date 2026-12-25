// Launcher for the native build of Naruto: Ultimate Ninja 3 in this folder. WPF, .NET Framework 4 (C# 5). Build: launcher\build.cmd
// The pictures in launcher\art come from the player's own copy of the game: keep them on this PC.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using IOPath = System.IO.Path;

[assembly: AssemblyTitle("Naruto Ultimate Ninja 3 Launcher")]

namespace Un3
{
    // Thick outlined lettering, as in the game's menus.
    public class Outlined : FrameworkElement
    {
        string text = ""; double size = 24, thickness = 4; Brush fill = Brushes.White, stroke = Brushes.Black;
        public string Text { get { return text; } set { text = value ?? ""; Changed(); } }
        public double Size { get { return size; } set { size = value; Changed(); } }
        public double Thickness { get { return thickness; } set { thickness = value; Changed(); } }
        public Brush Fill { get { return fill; } set { fill = value; InvalidateVisual(); } }
        public Brush Stroke { get { return stroke; } set { stroke = value; InvalidateVisual(); } }
        void Changed() { InvalidateMeasure(); InvalidateVisual(); }
        FormattedText Words()
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Impact, Segoe UI Black"), FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), size, Brushes.Black);
        }
        protected override Size MeasureOverride(Size available) { FormattedText t = Words(); return new Size(t.WidthIncludingTrailingWhitespace + thickness + size * 0.16, t.Height + thickness); }
        protected override void OnRender(DrawingContext d)
        {
            Geometry g = Words().BuildGeometry(new Point(thickness / 2, thickness / 2));
            d.DrawGeometry(null, new Pen(stroke, thickness) { LineJoin = PenLineJoin.Round }, g);
            d.DrawGeometry(fill, null, g);
        }
    }

    // The swirl.
    public class Spiral : FrameworkElement
    {
        double size = 30; Color color = Colors.OrangeRed;
        public double Size { get { return size; } set { size = value; InvalidateMeasure(); } }
        public Color Color { get { return color; } set { color = value; InvalidateVisual(); } }
        protected override Size MeasureOverride(Size a) { return new Size(size, size); }
        protected override void OnRender(DrawingContext d)
        {
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                List<Point> p = new List<Point>();
                for (int i = 0; i <= 150; ++i) { double a = i / 150.0 * Math.PI * 5.2, r = size * 0.44 * i / 150.0; p.Add(new Point(size / 2 + r * Math.Cos(a), size / 2 + r * Math.Sin(a))); }
                c.BeginFigure(p[0], false, false); c.PolyLineTo(p.Skip(1).ToList(), true, true);
            }
            d.DrawGeometry(null, new Pen(new SolidColorBrush(color), size * 0.085) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
    }

    class MenuItem
    {
        public Button Button; public Outlined Words; public Border Plate, Icon; public string Name, Help;
    }

    class Launcher : Window
    {
        const long CardBytes = 8650752;
        readonly string root = Native.Root;
        readonly Grid ui;
        readonly List<MenuItem> menu = new List<MenuItem>();
        readonly Dictionary<string, string> own = new Dictionary<string, string>();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly Random dice = new Random(3);
        readonly bool motion = SystemParameters.ClientAreaAnimation;
        Process game, server, setup; Progress step = new Progress(); bool setupStopped, painting; readonly List<UIElement> plain = new List<UIElement>(); bool stopping, warned, online; string page = "";

        T Find<T>(string name) where T : class { return ui.FindName(name) as T; }
        string Art(string f) { return IOPath.Combine(root, "launcher", "art", f); }
        string Card { get { return Native.Card; } }
        string Backups { get { return Native.Backups; } }
        string Log { get { return Native.Log; } }
        string Ini { get { return Native.Ini; } }
        string Exe { get { return Native.Exe; } }
        bool Installed { get { return File.Exists(Exe); } }
        string Iso { get { return own.ContainsKey("iso") ? own["iso"] : ReadLines(IOPath.Combine(root, "iso_path.txt")).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? ""; } }   // iso_path.txt: written by scripts/port_win.py

        ImageSource Picture(string f)
        {
            try { BitmapImage b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(Art(f)); b.EndInit(); b.Freeze(); return b; } catch { return null; }
        }

        Launcher()
        {
            Title = "Naruto Ultimate Ninja 3"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanMinimize; WindowStartupLocation = WindowStartupLocation.CenterScreen; SizeToContent = SizeToContent.WidthAndHeight;
            Background = new SolidColorBrush(Color.FromRgb(16, 5, 2)); UseLayoutRounding = true;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Launcher.xaml")) ui = (Grid)XamlReader.Load(s);
            // a screen too small for the whole window gets a smaller one
            double fit = Math.Min(1, Math.Min(SystemParameters.WorkArea.Width / 1140, SystemParameters.WorkArea.Height / 676));
            if (fit < 1) ui.LayoutTransform = new ScaleTransform(fit, fit);
            Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(122, 67, 31)), BorderThickness = new Thickness(2), Child = ui };
            try { Native.Ensure(); } catch { }
            Dress();
            foreach (string l in ReadLines(Native.Own)) { int i = l.IndexOf('='); if (i > 0) own[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }

            Add("PLAY", "\u5FCD", "Start Ultimate Ninja 3 at its original speed.");
            Add("ONLINE", "\u5BFE", "Fight a friend over the internet.");
            Add("SETTINGS", "\u8853", "Change the window, the picture shape and the graphics.");
            Add("CONTROLS", "\u624B", "See which keys are which PlayStation 2 buttons.");
            Add("SAVES", "\u5DFB", "Back up your memory card, bring one back or import one.");

            Find<Grid>("Bar").MouseLeftButtonDown += delegate { DragMove(); };
            Find<Button>("Small").Click += delegate { WindowState = WindowState.Minimized; };
            Find<Button>("Close").Click += delegate { Close(); };
            Find<Button>("Start").Click += delegate { Play(); };
            Find<Button>("Stop").Click += delegate { StopGame(); };
            PreviewKeyDown += Keys;
            Closing += (o, e) => { if (setup != null && MessageBox.Show(this, "The game is still being installed. Stop it and close?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) e.Cancel = true; else if (Native.Data != null && game != null) { e.Cancel = true; Say("Close the game first."); } /* RecompLauncher takes this window for the game */ };
            Closed += delegate { Keep(); if (setup != null) EndSetup(); if (game != null && online && !Read(Log).Contains("both ready")) EndGame(); /* still looking for the other player: it has no window of its own yet */ if (Serving) try { server.Kill(); } catch { } };
            watch.Tick += delegate { Watch(); }; watch.Start();
            Loaded += delegate { if (motion) { Fire(); Breathe(); } menu[0].Button.Focus(); };
            Open("PLAY");
            if (!Installed) Say("Welcome! Press INSTALL and choose your own Ultimate Ninja 3 disc image.");
            else if (!File.Exists(Iso)) Say("Your game disc image was not found. Press START to choose it.");
            else if (!ArtMaker.Complete(IOPath.Combine(root, @"launcher\art"))) { Paint(Iso, bad => Say(bad == null ? "Press START and have a good fight!" : "The launcher's pictures could not be made: " + bad + ".")); Say("Making the launcher's pictures from your game. One moment..."); }
        }

        // The game's own pictures when they are there; ArtMaker makes them after installing.
        void Dress()
        {
            Find<Image>("Back").Source = Picture("title.jpg"); Find<Image>("Gate").Source = Picture("gate.jpg"); Find<Image>("Logo").Source = Picture("logo.png"); Find<Image>("Chibi").Source = Picture("busy.png");
            try { using (MemoryStream m = new MemoryStream(File.ReadAllBytes(Art("icon.ico")))) Icon = BitmapFrame.Create(m, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); } catch { }
            foreach (UIElement e in plain) ui.Children.Remove(e); plain.Clear();
            if (Find<Image>("Logo").Source == null) Plain();
        }

        void Paint(string iso, Action<string> done)
        {
            painting = true;
            System.Threading.Thread t = new System.Threading.Thread(delegate () { string bad = ArtMaker.Make(root, iso); Dispatcher.BeginInvoke(new Action(delegate { painting = false; Dress(); done(bad); })); });
            t.SetApartmentState(System.Threading.ApartmentState.STA); t.IsBackground = true; t.Start();
        }

        // Without launcher\art (made from captures of one's own game, so never passed on): drawn here instead.
        void Plain()
        {
            int at = ui.Children.IndexOf(Find<Image>("Logo"));
            Rectangle sky = new Rectangle { Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromRgb(20, 8, 12), 0), new GradientStop(Color.FromRgb(74, 18, 10), 0.62), new GradientStop(Color.FromRgb(176, 62, 12), 1) }, 90) };
            ui.Children.Insert(0, sky); plain.Add(sky);
            Spiral big = new Spiral { Size = 520, Color = Color.FromArgb(26, 255, 190, 90), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 60, 60) };
            ui.Children.Insert(1, big); plain.Add(big);
            StackPanel t = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(40, 58, 0, 0) };
            t.Children.Add(new Outlined { Text = "ULTIMATE", Size = 56, Thickness = 9, Fill = new SolidColorBrush(Color.FromRgb(255, 190, 40)), Stroke = new SolidColorBrush(Color.FromRgb(58, 18, 4)), HorizontalAlignment = HorizontalAlignment.Left });
            t.Children.Add(new Outlined { Text = "NINJA 3", Size = 78, Thickness = 11, Fill = new SolidColorBrush(Color.FromRgb(240, 90, 16)), Stroke = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(18, -14, 0, 0) });
            ui.Children.Insert(at + 3, t); plain.Add(t);
        }

        static IEnumerable<string> ReadLines(string f) { try { return File.ReadAllLines(f); } catch { return new string[0]; } }
        void Say(string t) { Find<TextBlock>("Help").Text = t; }

        // ---- the menu ----

        void Add(string name, string sign, string help)
        {
            MenuItem m = new MenuItem { Name = name, Help = help };
            Grid g = new Grid { Height = 54 };
            m.Plate = new Border { Margin = new Thickness(36, 7, 0, 7), CornerRadius = new CornerRadius(4, 22, 22, 4), Background = new LinearGradientBrush(Color.FromArgb(235, 247, 232, 196), Color.FromArgb(60, 226, 197, 139), 0) };
            m.Icon = new Border { Width = 50, Height = 50, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(3), BorderBrush = new SolidColorBrush(Color.FromRgb(42, 20, 8)) };
            m.Icon.Child = new TextBlock { Text = sign, FontFamily = new FontFamily("Yu Mincho, MS Mincho, Yu Gothic"), FontWeight = FontWeights.Bold, FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            m.Words = new Outlined { Text = name, Size = 32, Thickness = 6, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(72, 0, 0, 0) };
            g.Children.Add(m.Plate); g.Children.Add(m.Icon); g.Children.Add(m.Words);
            m.Button = new Button { Content = g, Style = (Style)ui.Resources["Bare"], Margin = new Thickness(0, 2, 0, 4), RenderTransform = new TranslateTransform() };
            AutomationProperties.SetName(m.Button, name);
            m.Button.Click += delegate { Open(name); };
            m.Button.MouseEnter += delegate { Slide(m, 16); if (game == null) Say(help); };
            m.Button.MouseLeave += delegate { Slide(m, page == name ? 10 : 0); };
            m.Button.GotKeyboardFocus += delegate { if (game == null) Say(help); };
            menu.Add(m); Find<StackPanel>("Menu").Children.Add(m.Button);
        }

        void Slide(MenuItem m, double x)
        {
            TranslateTransform t = (TranslateTransform)m.Button.RenderTransform;
            if (motion) t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(130)) { DecelerationRatio = 1 }); else t.X = x;
        }

        void Open(string name)
        {
            bool same = page == name; page = name;
            foreach (MenuItem m in menu)
            {
                bool on = m.Name == name;
                m.Words.Fill = new SolidColorBrush(on ? Color.FromRgb(226, 48, 14) : Color.FromRgb(58, 33, 19));
                m.Words.Stroke = Brushes.White;
                m.Icon.Background = on ? (Brush)ui.Resources["Fire"] : new SolidColorBrush(Color.FromRgb(201, 190, 150));
                ((TextBlock)m.Icon.Child).Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(70, 52, 34));
                m.Plate.Opacity = on ? 1 : 0.72;
                Slide(m, on ? 10 : 0);
                if (on && game == null) Say(name == "PLAY" && !Installed ? "Welcome! Press INSTALL and choose your own Ultimate Ninja 3 disc image." : m.Help);
            }
            bool home = name == "PLAY";
            Find<Grid>("Scroll").Visibility = home ? Visibility.Collapsed : Visibility.Visible;
            Fade(Find<Image>("Gate"), home ? 0 : 1);
            ShowHero();
            if (home) return;
            Find<Outlined>("PageTitle").Text = name;
            Grid p = Find<Grid>("Page"); p.Children.Clear();
            p.Children.Add(name == "INSTALL" ? InstallPage() : name == "ONLINE" ? OnlinePage() : name == "SETTINGS" ? SettingsPage() : name == "CONTROLS" ? ControlsPage() : SavesPage());
            if (motion && !same) Find<ScaleTransform>("Unroll").BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.08, 1, TimeSpan.FromMilliseconds(260)) { DecelerationRatio = 0.9 });
        }

        void Fade(UIElement e, double to) { if (motion) e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(300))); else e.Opacity = to; }

        void ShowHero()
        {
            bool home = page == "PLAY";
            Find<Outlined>("StartText").Text = Installed ? "START" : "INSTALL"; Find<Outlined>("StartText").Size = Installed ? 46 : 38;
            Find<Grid>("Hero").Visibility = home && game == null ? Visibility.Visible : Visibility.Collapsed;
            Find<Grid>("Busy").Visibility = home && game != null ? Visibility.Visible : Visibility.Collapsed;
        }

        void Keys(object s, KeyEventArgs e)
        {
            int at = menu.FindIndex(m => m.Button.IsKeyboardFocused);
            if (e.Key == Key.Escape && page != "PLAY") { Open("PLAY"); menu[0].Button.Focus(); e.Handled = true; }
            else if (at >= 0 && (e.Key == Key.Down || e.Key == Key.Up)) { menu[(at + (e.Key == Key.Down ? 1 : menu.Count - 1)) % menu.Count].Button.Focus(); e.Handled = true; }
            else if (at == 0 && e.Key == Key.Enter && page == "PLAY" && game == null) { Play(); e.Handled = true; }
        }

        // ---- movement ----

        void Fire()
        {
            Canvas c = Find<Canvas>("Embers");
            for (int i = 0; i < 34; ++i)
            {
                double size = 2 + dice.NextDouble() * 4.5, x = dice.NextDouble() * 1120, seconds = 5 + dice.NextDouble() * 7;
                Ellipse e = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(dice.Next(3) == 0 ? Color.FromRgb(255, 222, 120) : Color.FromRgb(255, 120, 30)), Opacity = 0 };
                Canvas.SetLeft(e, x); Canvas.SetTop(e, 660); c.Children.Add(e);
                TimeSpan begin = TimeSpan.FromSeconds(-dice.NextDouble() * seconds); Duration d = TimeSpan.FromSeconds(seconds);
                e.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(660, 40 + dice.NextDouble() * 260, d) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin });
                e.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(x, x + dice.Next(-90, 130), d) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin });
                DoubleAnimationUsingKeyFrames o = new DoubleAnimationUsingKeyFrames { Duration = d, RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin };
                o.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0))); o.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromPercent(0.2))); o.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
                e.BeginAnimation(OpacityProperty, o);
            }
        }

        void Breathe()
        {
            DropShadowEffect glow = Find<System.Windows.Shapes.Path>("StartPlate").Effect as DropShadowEffect;
            if (glow != null && !glow.IsFrozen) glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(14, 40, TimeSpan.FromSeconds(1.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            TranslateTransform t = new TranslateTransform(); Find<Image>("Chibi").RenderTransform = t;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -5, TimeSpan.FromSeconds(0.45)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
        }

        // ---- pages ----

        TextBlock Ink(string text, double size, bool bold) { return new TextBlock { Text = text, Style = (Style)ui.Resources["Ink"], FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal }; }
        Button Plaque(string text, Action click) { Button b = new Button { Content = text, Style = (Style)ui.Resources["Plaque"], Margin = new Thickness(0, 0, 12, 0) }; b.Click += delegate { click(); }; return b; }

        string Get(string key, string otherwise)
        {
            foreach (string l in ReadLines(Ini)) { Match m = Regex.Match(l, @"^\s*" + Regex.Escape(key) + @"\s*=\s*(.*?)\s*$"); if (m.Success) return m.Groups[1].Value; }
            return otherwise;
        }
        void Set(string key, string value)
        {
            List<string> l = ReadLines(Ini).ToList(); int at = l.FindIndex(x => Regex.IsMatch(x, @"^\s*" + Regex.Escape(key) + @"\s*="));
            string line = key + " = " + value;
            if (at >= 0) l[at] = line; else { int s = l.FindIndex(x => x.Trim() == "[recomp]"); if (s < 0) { l.Insert(0, "[recomp]"); s = 0; } l.Insert(s + 1, line); }
            try { File.WriteAllLines(Ini, l.ToArray()); } catch (Exception e) { Say("The setting could not be saved: " + e.Message); }
        }

        // A row with the game's own kind of switch: arrow, value, arrow.
        UIElement Row(string label, string help, string key, string[] values, string[] names, string otherwise)
        {
            Grid g = new Grid { Height = 50 }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(296) });
            TextBlock t = Ink(label, 17, true); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t);
            int at = Math.Max(0, Array.FindIndex(values, v => string.Equals(v, Get(key, otherwise), StringComparison.OrdinalIgnoreCase)));
            TextBlock value = new TextBlock { Text = names[at], Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold, FontSize = 15.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            DockPanel box = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Height = 38 };
            Action<int> move = step => { at = (at + step + values.Length) % values.Length; value.Text = names[at]; Set(key, values[at]); Say(help + (game != null ? " It counts from the next start." : "")); };
            foreach (int step in new[] { -1, 1 })
            {
                int by = step;
                Button b = new Button { Style = (Style)ui.Resources["Bare"], Width = 36, Content = new Polygon { Points = step < 0 ? new PointCollection { new Point(24, 7), new Point(8, 19), new Point(24, 31) } : new PointCollection { new Point(12, 7), new Point(28, 19), new Point(12, 31) }, Fill = (Brush)ui.Resources["Fire"], Stroke = new SolidColorBrush(Color.FromRgb(42, 20, 8)), StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round } };
                AutomationProperties.SetName(b, label + (step < 0 ? ": previous" : ": next")); b.Click += delegate { move(by); };
                DockPanel.SetDock(b, step < 0 ? Dock.Left : Dock.Right); box.Children.Add(b);
            }
            box.Children.Add(new Border { Background = (Brush)ui.Resources["Wood"], BorderBrush = new SolidColorBrush(Color.FromRgb(42, 20, 8)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(5), Child = value });
            Grid.SetColumn(box, 1); g.Children.Add(box); g.Background = Brushes.Transparent; g.MouseEnter += delegate { Say(help); };
            return g;
        }

        static string OnlineState(string log)
        {
            Match m = Regex.Matches(log, @"\[online\] step \d+, ping (\d+) ms, (\w+)").Cast<Match>().LastOrDefault();
            if (m != null) return "Online match running. Delay to the other player: " + m.Groups[1].Value + " ms" + (m.Groups[2].Value == "server" ? ", through the server." : m.Groups[2].Value == "steam" ? ", through Steam." : ".");
            if (log.Contains("backend ready")) return "The match is starting. Both players choose together from the title screen.";
            if (log.Contains("connected as player")) return "Found the other player. You are player " + Regex.Match(log, @"connected as player (\d)").Groups[1].Value + ".";
            if (log.Contains("waiting for the other player")) return "Waiting for the other player. They need the same room code.";
            return log.Contains("asking Steam") ? "Connecting to Steam..." : "Looking for the server...";
        }

        TextBox Field(StackPanel to, string label, string key, string otherwise, int most, double width)
        {
            Grid g = new Grid { Height = 50 }; TextBlock t = Ink(label, 17, true); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t);
            TextBox b = new TextBox { Text = Own(key, otherwise), MaxLength = most, Width = width, Height = 36, FontSize = 17, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI"), Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(255, 250, 235)), Foreground = new SolidColorBrush(Color.FromRgb(42, 20, 8)), BorderBrush = new SolidColorBrush(Color.FromRgb(90, 47, 22)), BorderThickness = new Thickness(2) };
            AutomationProperties.SetName(b, label); b.TextChanged += delegate { own[key] = b.Text.Trim(); }; b.LostFocus += delegate { Keep(); };
            g.Children.Add(b); to.Children.Add(g); return b;
        }

        bool HasSteam { get { return File.Exists(IOPath.Combine(root, @"build\native-un3\steam_api64.dll")); } }
        UIElement OnlinePage()
        {
            StackPanel s = new StackPanel(); bool steam = Own("route", HasSteam ? "steam" : "server") == "steam";
            Grid way = new Grid { Height = 50 }; TextBlock wt = Ink("Connect through", 17, true); wt.VerticalAlignment = VerticalAlignment.Center; way.Children.Add(wt);
            Button wb = Plaque(steam ? "Steam" : "My own server", delegate { own["route"] = steam ? "server" : "steam"; Keep(); Open("ONLINE"); Say(steam ? "For a server you or a friend runs." : "Both of you need Steam open, each with your own account."); });
            wb.Width = 296; wb.Margin = new Thickness(0); wb.HorizontalAlignment = HorizontalAlignment.Right; wb.VerticalAlignment = VerticalAlignment.Center; way.Children.Add(wb); s.Children.Add(way);
            TextBox where = steam ? null : Field(s, "Server", "server", "", 80, 296), room = Field(s, "Room code", "room", "", 12, 296);
            room.CharacterCasing = CharacterCasing.Upper;
            Grid g = new Grid { Height = 50 }; TextBlock t = Ink("Button delay", 17, true); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t);
            string[] names = { "1 - quickest", "2 - normal", "3 - far away", "4 - very far away" }; int at = Math.Max(0, Math.Min(3, int.Parse(Regex.IsMatch(Own("delay", "2"), "^[1-4]$") ? Own("delay", "2") : "2") - 1));
            Button d = Plaque(names[at], delegate { }); d.Width = 296; d.Margin = new Thickness(0); d.HorizontalAlignment = HorizontalAlignment.Right; d.VerticalAlignment = VerticalAlignment.Center;
            d.Click += delegate { at = (at + 1) % 4; d.Content = names[at]; own["delay"] = (at + 1).ToString(); Keep(); Say("Higher feels a little slower but jumps less with a far away friend. Player 1's choice counts."); };
            g.Children.Add(d); s.Children.Add(g);
            WrapPanel b = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
            b.Children.Add(Plaque("Fight!", delegate
            {
                string to = steam ? "" : where.Text.Trim(), code = room.Text.Trim();
                if (!steam && !Regex.IsMatch(to, @"^[A-Za-z0-9.\-]+(:\d{1,5})?$")) { Say("Fill in the server's address first, for example 203.0.113.5"); return; }
                if (!Regex.IsMatch(code, "^[A-Z0-9]{3,12}$")) { Say("Choose a room code of 3 to 12 letters or numbers, the same one for both of you."); return; }
                Keep(); if (steam && !HasSteam) { Say("This build has no Steam in it. It needs Valve's Steamworks SDK in third_party\\steamworks when installing."); return; }
                if (steam) { if (Process.GetProcessesByName("steam").Length == 0) { Say("Open Steam and sign in first, then press Fight! again."); return; } Play("steam=1;room=" + code); return; }
                Play("server=" + (to.Contains(":") ? to : to + ":47733") + ";room=" + code);
            }));
            b.Children.Add(Plaque("New code", delegate
            {
                byte[] x = new byte[6]; using (System.Security.Cryptography.RandomNumberGenerator q = System.Security.Cryptography.RandomNumberGenerator.Create()) q.GetBytes(x);
                room.Text = new string(x.Select(v => "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"[v % 32]).ToArray()); Keep(); Say("Give this code to your friend.");
            }));
            Button host = Plaque("", delegate { }); Action name = delegate { host.Content = Serving ? "Stop my server" : "Run a server here"; }; name();
            host.Click += delegate { Serve(); name(); if (Serving && where.Text.Trim().Length == 0) where.Text = "127.0.0.1"; }; if (!steam) b.Children.Add(host); s.Children.Add(b);
            TextBlock n = Ink((steam ? "You both type the same room code. Steam will show you as playing Spacewar, its test game. " : "") + "You play with a copy of player 1's memory card. Nothing is saved to your own card online.", 15, false); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(0, 16, 0, 0); s.Children.Add(n);
            return s;
        }

        bool Serving { get { return server != null && !server.HasExited; } }
        void Serve()
        {
            if (Serving) { try { server.Kill(); } catch { } server = null; Say("Your server has stopped."); return; }
            string exe = IOPath.Combine(root, @"build\server\un3-server.exe");
            if (!File.Exists(exe)) { Say("The server program is missing: build\\server\\un3-server.exe"); return; }
            try { server = Process.Start(new ProcessStartInfo(exe, "47733") { UseShellExecute = false, CreateNoWindow = true }); Say("Your server runs while this window is open. Friends outside your home need UDP port 47733 opened in your router."); }
            catch (Exception e) { Say("The server did not start: " + e.Message); }
        }

        UIElement SettingsPage()
        {
            StackPanel s = new StackPanel();
            s.Children.Add(Row("Screen", "Play in a window or fill the screen.", "screen_mode", new[] { "Windowed", "Borderless", "Fullscreen" }, new[] { "Window", "Borderless full screen", "Full screen" }, "Windowed"));
            s.Children.Add(Row("Window size", "How big the picture is. Larger sizes are also sharper.", "resolution", new[] { "960x720", "1280x720", "1600x900", "1920x1080", "2560x1440" }, new[] { "960 x 720", "1280 x 720", "1600 x 900", "1920 x 1080", "2560 x 1440" }, "1280x720"));
            s.Children.Add(Row("Picture shape", "4:3 is the original shape. 16:9 stretches the picture to fill a wide screen.", "aspect", new[] { "4:3", "16:9" }, new[] { "4:3 (original)", "16:9 (stretched)" }, "4:3"));
            s.Children.Add(Row("Texture detail", "Keeps floors and walls clear at an angle.", "aniso", new[] { "Off", "4x", "16x" }, new[] { "Original", "Sharper (4x)", "Sharpest (16x)" }, "Off"));
            s.Children.Add(Row("Smooth display", "V-Sync stops the picture from tearing.", "vsync", new[] { "On", "Off" }, new[] { "On", "Off" }, "On"));
            s.Children.Add(Row("Graphics system", "Leave this on Automatic unless the picture is wrong or stays black.", "gsdx_api", new[] { "Auto", "D3D12", "D3D11", "Vulkan" }, new[] { "Automatic", "DirectX 12", "DirectX 11", "Vulkan" }, "Auto"));
            Button again = Plaque("Install from a disc image...", delegate { Open("INSTALL"); }); again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(again);
            return s;
        }

        // ---- installing: the game is built on this PC from the player's own disc image ----

        UIElement InstallPage()
        {
            StackPanel s = new StackPanel();
            TextBlock a = Ink(Installed ? "The game is installed. Install again after an update, or if it no longer starts." : "The game is made on your PC, from your own disc image.", 17, true); a.TextWrapping = TextWrapping.Wrap; s.Children.Add(a);
            TextBlock b = Ink("You need the US version (SLUS-21727) as an .iso file. It takes about 5 to 30 minutes and 4 GB of space, and your PC will be busy meanwhile. Your saves are kept.", 15, false); b.TextWrapping = TextWrapping.Wrap; b.Margin = new Thickness(0, 8, 0, 16); s.Children.Add(b);
            WrapPanel w = new WrapPanel();
            Button go = Plaque("Choose disc image...", ChooseDisc); go.IsEnabled = setup == null; w.Children.Add(go);
            Button no = Plaque("Cancel", delegate { if (setup != null && MessageBox.Show(this, "Stop installing?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) EndSetup(); }); no.Visibility = setup == null ? Visibility.Collapsed : Visibility.Visible; w.Children.Add(no); s.Children.Add(w);
            if (setup != null)
            {
                Grid bar = new Grid { Height = 26, Margin = new Thickness(0, 22, 0, 8) };
                bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(255, 250, 235)), BorderBrush = new SolidColorBrush(Color.FromRgb(90, 47, 22)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(5) });
                fill = new Border { Background = (Brush)ui.Resources["Fire"], Margin = new Thickness(4), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }; bar.Children.Add(fill); s.Children.Add(bar);
                state = Ink("", 15, true); state.TextWrapping = TextWrapping.Wrap; s.Children.Add(state); ShowSetup();
            }
            return s;
        }
        Border fill; TextBlock state;

        void ChooseDisc()
        {
            if (setup != null) return;
            if (game != null) { Say("Close the game first."); return; }
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose your own Naruto Ultimate Ninja 3 disc image (US)", Filter = "Disc images (*.iso)|*.iso|All files|*.*" };
            if (d.ShowDialog(this) == true) Install(d.FileName);
        }

        void Install(string iso)
        {
            if (painting) { Say("One moment, the launcher's pictures are being made. Then try again."); return; }
            string bad = Native.Wrong(iso) ?? Native.Hindrance(); if (bad != null) { Say(bad); return; }
            ProcessStartInfo i = Native.Builder(iso);
            StreamWriter log = null;
            try { Native.Ensure(); log = new StreamWriter(Native.InstallLog, false) { AutoFlush = true }; } catch { }
            Process p = new Process { StartInfo = i, EnableRaisingEvents = true };
            DataReceivedEventHandler line = (o, e) => { if (e.Data == null) return; if (log != null) lock (log) log.WriteLine(e.Data); Dispatcher.BeginInvoke(new Action(delegate { SetupSays(e.Data); })); };
            p.OutputDataReceived += line; p.ErrorDataReceived += line;
            p.Exited += delegate { p.WaitForExit(); int code = p.ExitCode; if (log != null) lock (log) log.Close(); Dispatcher.BeginInvoke(new Action(delegate { SetupEnds(code, iso); })); };
            setupStopped = false; step = new Progress();
            try { Native.Unfinished(); p.Start(); } catch (Exception e) { Say("The installer did not start: " + e.Message); return; }
            setup = p; p.BeginOutputReadLine(); p.BeginErrorReadLine();
            Open("INSTALL"); Say("Installing. You can leave this window in the background.");
        }

        void SetupSays(string t)
        {
            step.Says(t);
            ShowSetup();
        }
        void ShowSetup() { if (setup == null || fill == null || page != "INSTALL") return; fill.Width = Math.Max(6, 516 * step.Part); state.Text = step.Text + "  " + (int)(step.Part * 100) + " %"; }
        void EndSetup() { setupStopped = true; try { Process.Start(new ProcessStartInfo("taskkill.exe", "/t /f /pid " + setup.Id) { UseShellExecute = false, CreateNoWindow = true }); } catch { } }
        void SetupEnds(int code, string iso)
        {
            bool good = code == 0 && Installed && !setupStopped; string art = "";
            if (good) { own["iso"] = iso; Keep(); try { Native.Finished(iso); } catch { } }
            if (good && !ArtMaker.Complete(IOPath.Combine(root, @"launcher\art")))
            {
                step.Part = 0.99; step.Text = "Making the launcher's pictures from your game..."; ShowSetup();
                Paint(iso, bad => { Finish(true, bad == null ? "" : " (The launcher's pictures could not be made: " + bad + ". It tries again next time.)"); }); return;
            }
            Finish(good, art);
        }
        void Finish(bool good, string art)
        {
            setup = null;
            Open(good ? "PLAY" : "INSTALL");
            Say(good ? "Installed. Press START and have a good fight!" + art : setupStopped ? "Installing was stopped. You can start it again; finished parts are kept." : "Installing did not work: " + (step.Last.Length > 110 ? step.Last.Substring(0, 110) + "..." : step.Last) + "  Details: games\\un3\\install.log");
        }

        UIElement ControlsPage()
        {
            string[,] rows = { { "\u2715  Confirm", "Z" }, { "\u25CB", "X" }, { "\u25FB", "A" }, { "\u25B3  Cancel", "S" }, { "L1 / R1", "Q / W" }, { "L2 / R2", "1 / 2" }, { "Move", "Arrow keys" }, { "Start", "Enter" }, { "Select", "Backspace" } };
            StackPanel s = new StackPanel(); Grid g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 5; ++i) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            for (int i = 0; i < rows.GetLength(0); ++i)
            {
                DockPanel d = new DockPanel { Margin = new Thickness(0, 0, 22, 0) };
                Border key = new Border { MinWidth = 54, Padding = new Thickness(11, 5, 11, 6), CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromRgb(255, 250, 235)), BorderBrush = new SolidColorBrush(Color.FromRgb(90, 47, 22)), BorderThickness = new Thickness(2, 2, 2, 5), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = rows[i, 1], FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold, FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(58, 33, 19)), HorizontalAlignment = HorizontalAlignment.Center } };
                DockPanel.SetDock(key, Dock.Right); d.Children.Add(key);
                TextBlock t = Ink(rows[i, 0], 17, true); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t);
                Grid.SetRow(d, i % 5); Grid.SetColumn(d, i / 5); g.Children.Add(d);
            }
            s.Children.Add(g);
            TextBlock n = Ink("Controllers work too: plug one in before you start the game.", 15, false); n.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(n);
            return s;
        }

        UIElement SavesPage()
        {
            StackPanel s = new StackPanel(); FileInfo f = new FileInfo(Card); bool used = f.Exists && Holds(Card, "BASLUS-21727");
            s.Children.Add(Ink(used ? "Your memory card has an Ultimate Ninja 3 save." : f.Exists ? "Your memory card has no Ultimate Ninja 3 save yet." : "There is no memory card yet. The game makes one the first time it starts.", 17, true));
            TextBlock w = Ink(f.Exists ? "Last written " + f.LastWriteTime.ToString("d MMMM yyyy, HH:mm") : "When the game asks to format the card, choose YES.", 15, false); w.Margin = new Thickness(0, 4, 0, 18); s.Children.Add(w);
            WrapPanel b = new WrapPanel(); Button back = Plaque("Back up now", BackUp); back.IsEnabled = f.Exists; b.Children.Add(back); b.Children.Add(Plaque("Import a card...", Import)); b.Children.Add(Plaque("Open folder", delegate { Directory.CreateDirectory(Backups); Process.Start("explorer.exe", "\"" + Backups + "\""); })); s.Children.Add(b);
            TextBlock h = Ink("Backups", 17, true); h.Margin = new Thickness(0, 22, 0, 6); s.Children.Add(h);
            List<FileInfo> all = Directory.Exists(Backups) ? new DirectoryInfo(Backups).GetFiles("*.ps2").OrderByDescending(x => x.LastWriteTime).Take(4).ToList() : new List<FileInfo>();
            if (all.Count == 0) s.Children.Add(Ink("No backups yet.", 15, false));
            foreach (FileInfo x in all)
            {
                FileInfo file = x; DockPanel d = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; Button r = Plaque("Bring back", delegate { Replace(file.FullName, "this backup"); }); r.Padding = new Thickness(0); r.Margin = new Thickness(0); r.FontSize = 13; AutomationProperties.SetName(r, "Bring back " + file.Name); DockPanel.SetDock(r, Dock.Right); d.Children.Add(r);
                TextBlock t = Ink(IOPath.GetFileNameWithoutExtension(file.Name), 15, false); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); s.Children.Add(d);
            }
            return s;
        }

        static bool Holds(string file, string text)
        {
            try { byte[] d; using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { d = new byte[s.Length]; int n = 0, r; while (n < d.Length && (r = s.Read(d, n, d.Length - n)) > 0) n += r; } return Encoding.ASCII.GetString(d).Contains(text); } catch { return false; }
        }
        string Copy(string prefix)
        {
            Directory.CreateDirectory(Backups); string to = IOPath.Combine(Backups, prefix + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".ps2"); File.Copy(Card, to, false); return to;
        }
        void BackUp() { try { Copy(""); Open("SAVES"); Say("Your memory card is backed up."); } catch (Exception e) { Say("The backup did not work: " + e.Message); } }
        void Import()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose an 8 MB PlayStation 2 memory card", Filter = "Memory cards (*.ps2)|*.ps2|All files|*.*" };
            if (d.ShowDialog(this) == true) Replace(d.FileName, "this card");
        }
        void Replace(string from, string what)
        {
            if (game != null) { Say("Close the game first: it is using the memory card."); return; }
            if (new FileInfo(from).Length != CardBytes) { Say("That file is not an 8 MB memory card image, so nothing was changed."); return; }
            if (MessageBox.Show(this, "Use " + what + " instead of the memory card you have now?\n\nThe one you have now is backed up first.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            try { if (File.Exists(Card)) Copy("Before change "); File.Copy(from, Card, true); Open("SAVES"); Say("Done. Your old memory card is in the backups."); } catch (Exception e) { Say("That did not work: " + e.Message); }
        }

        // ---- the game ----

        void Keep() { try { File.WriteAllLines(Native.Own, own.Select(k => k.Key + "=" + k.Value).ToArray()); } catch { } }
        string Own(string key, string otherwise) { return own.ContainsKey(key) && own[key].Length > 0 ? own[key] : otherwise; }

        void Play() { Play(null); }
        void Play(string match)
        {
            if (game != null) { Say("The game is already open."); return; }
            if (setup != null || !Installed) { Open("INSTALL"); return; }
            if (painting) { Say("One moment, the launcher's pictures are being made..."); return; }
            if (!File.Exists(Iso))
            {
                Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = "Choose your Naruto Ultimate Ninja 3 disc image", Filter = "Disc images (*.iso)|*.iso|All files|*.*" };
                if (d.ShowDialog(this) != true) { Say("The game needs your disc image to start."); return; }
                own["iso"] = d.FileName; Keep();
            }
            if (!File.Exists(Exe)) { Say("The game program is missing: build\\native-un3\\ps2run.exe"); return; }
            ProcessStartInfo i = Native.Game(Iso);
            online = match != null; if (online) { i.EnvironmentVariables["PS2_ONLINE"] = match; i.EnvironmentVariables["PS2_ONLINE_DELAY"] = Own("delay", "2"); }
            try { Native.Ensure(); File.Delete(Log); game = Process.Start(i); } catch (Exception e) { game = null; Say("The game did not start: " + e.Message); return; }
            stopping = warned = false; Open("PLAY"); Say(online ? "Connecting..." : "Starting the game...");
        }

        static string Read(string f) { try { using (FileStream s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (StreamReader r = new StreamReader(s)) return r.ReadToEnd(); } catch { return ""; } }

        void Watch()
        {
            if (game == null) return;
            string log = Read(Log);
            if (!game.HasExited)
            {
                if (!warned && log.Contains("using software GS")) { warned = true; Say("The fast graphics did not start, so battles will be slow. Try another Graphics system in Settings."); }
                else if (!warned && online && page == "PLAY") Say(OnlineState(log));
                else if (!warned && page == "PLAY") Say(log.Contains("backend ready") ? "Playing. Have a good fight!" : "Starting the game...");
                return;
            }
            Match m = Regex.Match(log, @"halted: (.+)"); string why = m.Success ? m.Groups[1].Value.Trim() : "";
            game = null; ShowHero();
            Match f = Regex.Match(log, @"\[online\] failed: (.+)");
            if (online && !stopping && (f.Success || why.StartsWith("online: "))) { Open("ONLINE"); Say("The match ended: " + (f.Success ? f.Groups[1].Value.Trim() : why.Substring(8)) + "."); return; }
            Say(stopping ? "The game was stopped." : why == "window closed" ? "Welcome back. Press START to play again." : "The game stopped by itself" + (why.Length > 0 ? ": " + why : "") + ". Details are in games\\un3\\last_run.log.");
            if (page == "SAVES") { string t = Find<TextBlock>("Help").Text; Open("SAVES"); Say(t); }
        }

        void EndGame() { try { if (game != null && !game.HasExited) Process.Start(new ProcessStartInfo("taskkill.exe", "/t /f /pid " + game.Id) { UseShellExecute = false, CreateNoWindow = true }); } catch { } }
        void StopGame()
        {
            if (game == null || MessageBox.Show(this, "Stop the game now? Anything you have not saved is lost.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            stopping = true;
            EndGame();
        }

        void Shots(string folder)
        {
            Action<string> save = n =>
            {
                Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                RenderTargetBitmap b = new RenderTargetBitmap(1120, 656, 96, 96, PixelFormats.Pbgra32); b.Render(ui);
                PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (FileStream f = File.Create(IOPath.Combine(folder, n + ".png"))) e.Save(f);
            };
            string[] names = menu.Select(m => m.Name).ToArray(); int at = 0;
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            t.Tick += delegate
            {
                if (at < names.Length) { save("ui-" + names[at].ToLower()); if (++at < names.Length) Open(names[at]); else { Open("PLAY"); Find<Grid>("Hero").Visibility = Visibility.Collapsed; Find<Grid>("Busy").Visibility = Visibility.Visible; Say("Playing. Have a good fight!"); } }
                else { save("ui-busy"); t.Stop(); Close(); }
            };
            t.Start();
        }

        // --install <iso> <folder>: the same as choosing that file, out of sight, with a picture now and then
        void InstallTest(string iso, string folder)
        {
            Install(iso); int k = 0; if (setup == null) { File.WriteAllText(IOPath.Combine(folder, "install-result.txt"), Find<TextBlock>("Help").Text); Close(); return; }
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            t.Tick += delegate
            {
                RenderTargetBitmap b = new RenderTargetBitmap(1120, 656, 96, 96, PixelFormats.Pbgra32); b.Render(ui); PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
                using (FileStream f = File.Create(IOPath.Combine(folder, "install-" + (k++ % 3) + ".png"))) e.Save(f);
                if (setup == null) { t.Stop(); File.WriteAllText(IOPath.Combine(folder, "install-result.txt"), Find<TextBlock>("Help").Text); Close(); }
            };
            t.Start();
        }

        public static int Show(string[] args, string iso)
        {
            Launcher w = new Launcher();
            if (iso != null) { w.own["iso"] = iso; if (w.Installed) w.Open("ONLINE"); }
            if (args.Length == 2 && args[0] == "--pictures") { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; w.ShowActivated = w.ShowInTaskbar = false; }
            if (args.Length == 3 && args[0] == "--install") { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.ShowActivated = w.ShowInTaskbar = false; w.Loaded += delegate { w.InstallTest(args[1], args[2]); }; }
            if (args.Length == 2 && args[0] == "--pictures") w.Loaded += delegate { w.Shots(args[1]); };   // for checking the layout
            return new Application().Run(w);
        }
    }
}
