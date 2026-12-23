using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Sonda
{
    /// <summary>Base da fita e do gráfico: mesmo eixo de tempo e mesmo cursor para todos os destinos.</summary>
    public abstract class Desenho : FrameworkElement
    {
        public static readonly DependencyProperty HostProperty = DependencyProperty.Register("Host", typeof(Host), typeof(Desenho), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public Host Host { get => (Host)GetValue(HostProperty); set => SetValue(HostProperty, value); }
        static event Action Pintar;
        public static event Action CursorMudou;
        public static void Redesenhar() => Pintar?.Invoke();
        public static bool Sobre { get; private set; }
        protected virtual double Esq => 0;

        protected Desenho()
        {
            Loaded += (_, __) => { Pintar -= InvalidateVisual; Pintar += InvalidateVisual; };
            Unloaded += (_, __) => Pintar -= InvalidateVisual;
        }

        protected struct Escala { public int Passo, Cols; public long Prim; public double Larg; }
        protected Escala Medidas(double w)
        {
            int p = Math.Max(1, (int)Math.Ceiling(Host.N * 3 / Math.Max(1, w))), c = (Host.N + p - 1) / p;
            return new Escala { Passo = p, Cols = c, Prim = FloorDiv((Host.S?.Rodada ?? 0) - 1, p) - c + 1, Larg = w / c };
        }
        static long FloorDiv(int a, int b) => (long)Math.Floor(a / (double)b);
        protected static void Juntar(Host h, long bloco, int passo, out float max, out bool falha)
        {
            max = float.NaN; falha = false;
            for (long r = bloco * passo; r < (bloco + 1) * passo; r++)
            {
                var v = h.Valor((int)r);
                if (float.IsNaN(v)) continue;
                if (v < 0) falha = true; else if (float.IsNaN(max) || v > max) max = v;
            }
        }
        protected static bool CulpaDoPai(Host h, long bloco, int passo)
        {
            int n = 0;
            for (var p = h.Pai; p != null && n++ < 50; p = p.Pai) { Juntar(p, bloco, passo, out _, out var f); if (f) return true; }
            return false;
        }

        public static void MoverCursor(int? r, bool mouse = false) { Sobre = mouse; if (Host.Cursor == r) return; Host.Cursor = r; CursorMudou?.Invoke(); Redesenhar(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Host.S == null || Host.S.Rodada == 0) return;
            var w = Math.Max(1, ActualWidth - Esq); var s = Medidas(w);
            var c = Math.Max(0, Math.Min(s.Cols - 1, (int)((e.GetPosition(this).X - Esq) / s.Larg)));
            var r = (s.Prim + c + 1) * s.Passo - 1;
            MoverCursor((int)Math.Max(Math.Max(0, Host.S.Rodada - Host.N), Math.Min(Host.S.Rodada - 1, r)), true);
        }
        protected override void OnMouseLeave(MouseEventArgs e) => MoverCursor(null);
    }

    public class Fita : Desenho
    {
        protected override void OnRender(DrawingContext g)
        {
            double w = ActualWidth, a = ActualHeight; var h = Host;
            g.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, a));
            if (h == null || Host.S == null || w < 4) return;
            var s = Medidas(w); double bw = Math.Max(1, s.Larg - 1);
            Brush tique = Tema.Cor("Tique"), queda = Tema.Cor("Queda"), dep = Tema.Cor("Dependente"), lento = Tema.Cor("Lento"), linha = Tema.Cor("Linha");
            for (int c = 0; c < s.Cols; c++)
            {
                long b = s.Prim + c; if (b < 0) continue;
                Juntar(h, b, s.Passo, out var m, out var f);
                double x = c * s.Larg;
                if (f && (h.Primeira < 0 || (b + 1) * s.Passo <= h.Primeira)) g.DrawRectangle(linha, null, new Rect(x, a - 2, bw, 2));   // nunca respondeu: desligado, não queda
                else if (f) g.DrawRectangle(CulpaDoPai(h, b, s.Passo) ? dep : queda, null, new Rect(x, 0, bw, a));
                else if (!float.IsNaN(m))
                {
                    var y = Math.Max(2, Math.Min(1, Math.Log(1 + m) / Math.Log(401)) * a);
                    g.DrawRectangle(m > Host.S.Cfg.Lento ? lento : tique, null, new Rect(x, a - y, bw, y));
                }
            }
            if (Host.Cursor is int k) { var c = Math.Floor(k / (double)s.Passo) - s.Prim; if (c >= 0) g.DrawRectangle(Tema.Cor("Texto"), null, new Rect(Math.Round(c * s.Larg + bw / 2), 0, 1, a)); }
        }
    }

    public class Grafico : Desenho
    {
        protected override double Esq => 56;
        static readonly double[] Passos = { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 };

        protected override void OnRender(DrawingContext g)
        {
            var h = Host; double w = ActualWidth - Esq, a = ActualHeight - 30;
            g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (h == null || Host.S == null || w < 40 || a < 20) return;
            var s = Medidas(w); var ms = new float[s.Cols]; var fs = new bool[s.Cols]; double max = 4;
            for (int c = 0; c < s.Cols; c++) { Juntar(h, s.Prim + c, s.Passo, out ms[c], out fs[c]); if (ms[c] > max) max = ms[c]; }
            double passo = Array.Find(Passos, p => max / p <= 4); if (passo == 0) passo = 5000;
            double topo = Math.Ceiling(max / passo) * passo; double Y(double v) => 8 + a - v / topo * a;
            var tx2 = Tema.Cor("Texto2"); var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var tipo = new Typeface("Segoe UI");
            FormattedText T(string t) => new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tipo, 12, tx2, dpi);
            for (double v = 0; v <= topo; v += passo)
            {
                g.DrawRectangle(Tema.Cor("Linha"), null, new Rect(Esq, Math.Round(Y(v)), w, 1));
                var t = T(v == 0 ? "0 ms" : v.ToString("0")); g.DrawText(t, new Point(Esq - 8 - t.Width, Y(v) - t.Height / 2));
            }
            for (int c = 0; c < s.Cols; c++)
                if (fs[c] && h.Primeira >= 0 && (s.Prim + c + 1) * s.Passo > h.Primeira)
                    g.DrawRectangle(Tema.Cor(CulpaDoPai(h, s.Prim + c, s.Passo) ? "Dependente" : "Queda"), null, new Rect(Esq + c * s.Larg, 8, Math.Max(1.5, s.Larg), a));
            var geo = new StreamGeometry();
            using (var p = geo.Open())
            {
                bool caneta = false;
                for (int c = 0; c < s.Cols; c++)
                {
                    if (float.IsNaN(ms[c])) { caneta = false; continue; }
                    var q = new Point(Esq + (c + .5) * s.Larg, Y(ms[c]));
                    if (caneta) p.LineTo(q, true, true); else p.BeginFigure(q, false, false);
                    caneta = true;
                }
            }
            g.DrawGeometry(null, new Pen(Tema.Cor("Destaque"), 1.75) { LineJoin = PenLineJoin.Round }, geo);
            int marcas = w < 420 ? 2 : 4; long ini = Math.Max(0, Host.S.Rodada - Host.N);
            for (int j = 0; j <= marcas; j++)
            {
                long r = Math.Min(Host.S.Rodada - 1, (s.Prim + j * (s.Cols - 1) / marcas) * s.Passo); if (r < ini) continue;
                var t = T(Host.S.Tempos[r % Host.N].ToString("HH:mm:ss"));
                g.DrawText(t, new Point(Math.Min(ActualWidth - t.Width, Math.Max(Esq, Esq + j / (double)marcas * w - t.Width / 2)), a + 12));
            }
            if (Host.Cursor is int k)
            {
                int c = (int)(Math.Floor(k / (double)s.Passo) - s.Prim); if (c < 0 || c >= s.Cols) return;
                double x = Esq + (c + .5) * s.Larg; g.DrawRectangle(Tema.Cor("Texto"), null, new Rect(Math.Round(x), 8, 1, a));
                if (!float.IsNaN(ms[c])) g.DrawEllipse(Tema.Cor("Destaque"), new Pen(Tema.Cor("Cartao"), 2), new Point(x, Y(ms[c])), 5, 5);
            }
        }
    }
}
