using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Sonda
{
    public partial class App : Application
    {
        Mutex unico;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ThreadPool.SetMinThreads(200, 200);    // consultas de DNS e ARP bloqueiam a thread
            DispatcherUnhandledException += (_, x) =>
            {
                try { File.AppendAllText(Path.Combine(Disco.Pasta, "erro.log"), $"{DateTime.Now:s} {x.Exception}\r\n\r\n"); } catch (Exception io) when (io is IOException || io is UnauthorizedAccessException) { }
                MessageBox.Show("Algo deu errado, mas o app continua aberto. Os detalhes estão em erro.log.\n\n" + x.Exception.Message, "Sonda", MessageBoxButton.OK, MessageBoxImage.Warning);
                x.Handled = true;
            };
            if (e.Args.Length > 0) { Linha(e.Args); return; }

            // duas janelas na mesma pasta gravariam as listas uma por cima da outra
            unico = new Mutex(true, "Sonda_" + Disco.Slug(Disco.Pasta), out var primeiro);
            if (!primeiro) { MessageBox.Show("A Sonda desta pasta já está aberta.", "Sonda"); Shutdown(); return; }
            Tema.Aplicar();
            SystemEvents.UserPreferenceChanged += (_, x) => { if (x.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke((Action)Tema.Aplicar); };
            MainWindow = new MainWindow();
            MainWindow.Show();
        }

        /// <summary>Sonda.exe --arquivo pcs.csv | --lista "RH" [--rodada 4] [--porta 5985] --csv saida.csv</summary>
        async void Linha(string[] a)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int fim = 2;
            try
            {
                var o = new Dictionary<string, string>();
                for (int i = 0; i + 1 < a.Length; i += 2) o[a[i].ToLowerInvariant()] = a[i + 1];
                if (a.Length % 2 == 0 && o.TryGetValue("--csv", out var csv) && (o.ContainsKey("--arquivo") || o.ContainsKey("--lista")))
                {
                    var c = Disco.LerConfig();
                    if (o.TryGetValue("--porta", out var p)) c.Porta = int.Parse(p);
                    c.Validar();
                    var s = Host.S = new Sessao(c);
                    s.Incluir(o.TryGetValue("--arquivo", out var arq) ? Leitor.Ler(Leitor.Decodificar(File.ReadAllBytes(arq))).Itens : Disco.LerLista(o["--lista"]), null);
                    int n = Math.Max(c.Falhas, o.TryGetValue("--rodada", out var r) ? int.Parse(r) : 4);
                    for (int i = 0; i < n; i++) { if (i > 0) await System.Threading.Tasks.Task.Delay(300); await s.Rodar(); }
                    File.WriteAllText(csv, s.Csv(s.Hosts), new UTF8Encoding(true));
                    fim = s.Hosts.All(h => h.Online) ? 0 : 1;     // 0 todos online, 1 há offline, 2 erro
                }
                else MessageBox.Show("Uso:\nSonda.exe --arquivo pcs.csv --csv saida.csv\nSonda.exe --lista \"RH\" --rodada 4 --porta 5985 --csv saida.csv", "Sonda");
            }
            catch (Exception x) { try { File.AppendAllText(Path.Combine(Disco.Pasta, "erro.log"), $"{DateTime.Now:s} {x}\r\n\r\n"); } catch (Exception io) when (io is IOException || io is UnauthorizedAccessException) { } }
            Shutdown(fim);
        }
    }

    /// <summary>Paleta do protótipo, clara ou escura conforme o Windows.</summary>
    public static class Tema
    {
        static readonly string[] Nomes = { "Fundo", "Barra", "Cartao", "Relevo", "Linha", "Contorno", "Texto", "Texto2", "Texto3", "Destaque", "SobreDestaque", "Selecao", "Tique", "Lento", "LentoTexto", "Queda", "QuedaTexto", "Dependente", "Ok" };
        const string Claro = "#fafafa #f0f0f1 #ffffff #ececee #17171717 #40171717 #171717 #4d4d50 #69696d #0b6478 #ffffff #e2eef1 #8f8f95 #d98200 #8f5400 #d22730 #b91c25 #ecb9bc #237a4b";
        const string Escuro = "#141415 #0f0f10 #19191b #252527 #17ededed #33ededed #ededed #adadb2 #929298 #67c5d8 #0d1a1d #1c2c30 #77777e #e8a33d #edb055 #e5484d #ff7b7f #5e3033 #4cc38a";
        public static bool EhEscuro { get; private set; }

        public static void Aplicar()
        {
            EhEscuro = (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) as int?) == 0;
            var v = (EhEscuro ? Escuro : Claro).Split(' ');
            for (int i = 0; i < v.Length; i++) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(v[i])); b.Freeze(); Application.Current.Resources[Nomes[i]] = b; }
            foreach (Window w in Application.Current.Windows) Moldura(w);
            Desenho.Redesenhar();
        }
        public static Brush Cor(string n) => (Brush)Application.Current.Resources[n];

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int t);
        public static void Moldura(Window w)
        {
            var h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return;
            int e = EhEscuro ? 1 : 0; DwmSetWindowAttribute(h, 20, ref e, 4);
        }
    }
}
