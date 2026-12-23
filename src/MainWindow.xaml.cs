using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sonda
{
    public partial class MainWindow : Window
    {
        const string NovaLista = "Nova lista…", PastaListas = "Abrir pasta das listas";
        readonly Config cfg = Disco.LerConfig();
        readonly ObservableCollection<Mudanca> registro = new ObservableCollection<Mudanca>();
        readonly ObservableCollection<Comando> comandos;
        readonly DispatcherTimer gravador = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        Sessao s; ListCollectionView vista; string lista = "", chave, log;
        bool carregando = true, sujo;
        CancellationTokenSource parar; Task ciclo = Task.CompletedTask; int resta;
        System.Windows.Forms.NotifyIcon bandeja; Action aoClicarBandeja; Mini mini;
        readonly Dictionary<string, TextBlock> fato = new Dictionary<string, TextBlock>();

        public MainWindow()
        {
            comandos = new ObservableCollection<Comando>(cfg.Comandos);
            InitializeComponent();
            Width = Math.Max(MinWidth, Math.Min(cfg.Largura, SystemParameters.WorkArea.Width)); Height = Math.Max(MinHeight, Math.Min(cfg.Altura, SystemParameters.WorkArea.Height));
            DataContext = cfg; lCmd.ItemsSource = comandos; tabLog.ItemsSource = registro;
            MontarFatos();
            Marcar(cModo, cfg.Pacotes, "Uma rodada de " + cfg.Pacotes); Marcar(cPorta, cfg.Porta, "Ping e porta " + cfg.Porta);
            kOcultar.IsChecked = cfg.OcultarFeitos;
            gravador.Tick += (_, __) => Gravar();
            Desenho.CursorMudou += () => { foreach (var h in s.Hosts) h.Avisar(); Detalhe(); CabecalhoAgora(); };
            SourceInitialized += (_, __) => Tema.Moldura(this);
            StateChanged += (_, __) => { bool m = WindowState == WindowState.Maximized; raiz.Margin = new Thickness(m ? 7 : 0); bMax.Content = m ? "\uE923" : "\uE922"; bMax.ToolTip = m ? "Restaurar" : "Maximizar"; };
            tab.IsVisibleChanged += (_, __) => AjustarColunas();
            tab.SizeChanged += (_, e) => { if (e.WidthChanged) AjustarColunas(); };
            var nomes = Disco.Nomes();
            Carregar(nomes.Contains(cfg.Lista) ? cfg.Lista : nomes.FirstOrDefault() ?? "Meus PCs");
        }

        static void Marcar(ComboBox c, int v, string texto)
        {
            var i = c.Items.Cast<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag == v.ToString());
            if (i == null) c.Items.Add(i = new ComboBoxItem { Tag = v.ToString(), Content = texto });
            c.SelectedItem = i;
        }

        // ---- listas ----
        void Carregar(string nome, bool iniciar = true)
        {
            Gravar();
            carregando = true;
            avisos.Children.Clear();     // "Desfazer" vale só para a lista em que foi feito
            Desenho.MoverCursor(null);
            var nova = new Sessao(cfg);
            var arq = Disco.Arquivo(nome);
            if (File.Exists(arq))
                Tentar(() =>
                {
                    var l = Leitor.Ler(Leitor.Decodificar(File.ReadAllBytes(arq)));
                    nova.Incluir(l.Itens, Sujar);
                    if (l.Erros.Count == 0) return;
                    File.Copy(arq, arq + ".original", true);   // salvar de novo descartaria essas linhas
                    Avisar(Plural(l.Erros.Count, "linha ignorada", "linhas ignoradas") + " em " + nome, "Uma cópia do arquivo ficou em listas\\" + nome + ".csv.original");
                }, "Não foi possível abrir a lista");
            s = Host.S = nova; lista = cfg.Lista = nome;
            vista = new ListCollectionView(s.Hosts) { Filter = o => Passa((Host)o) };
            vista.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Host.Grupo)));
            foreach (var c in tab.Columns) c.SortDirection = null;
            tab.ItemsSource = vista;
            tBusca.Text = ""; fTodos.IsChecked = true;
            ListarNomes();
            carregando = false;
            Remontar();
            if (iniciar && s.Hosts.Count > 0) Iniciar(); else Parar();
        }
        void ListarNomes()
        {
            var antes = carregando; carregando = true;
            var n = Disco.Nomes(); if (!n.Contains(lista)) n.Insert(0, lista);
            n.Add(NovaLista); n.Add(PastaListas);
            cLista.ItemsSource = n; cLista.SelectedItem = lista;
            carregando = antes;
        }
        void AbrirListas(object o, EventArgs e) => ListarNomes();
        void MudarLista(object o, SelectionChangedEventArgs e)
        {
            if (carregando || !(cLista.SelectedItem is string n) || n == lista) return;
            if (n != NovaLista && n != PastaListas) { Carregar(n); return; }
            carregando = true; cLista.SelectedItem = lista; carregando = false;
            Dispatcher.BeginInvoke((Action)(() => { if (n == NovaLista) Incluir(null, true); else AbrirPasta("listas"); }));
        }
        bool pendente;
        void Sujar()
        {
            sujo = true; gravador.Stop(); gravador.Start();
            if (pendente) return;
            pendente = true;
            Dispatcher.BeginInvoke((Action)(() => { pendente = false; if (carregando) return; if (Chave() != chave) Remontar(); else Barra(); }));
        }
        void Gravar()
        {
            gravador.Stop();
            if (!sujo || s == null) return;
            sujo = false;
            if (!Tentar(() => Disco.SalvarLista(lista, s.Hosts), "Não foi possível salvar a lista")) sujo = true;
        }
        bool Tentar(Action a, string titulo)
        {
            try { a(); return true; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Avisar(titulo, e.Message); return false; }
        }
        void AbrirPasta(string sub) => Tentar(() => { var p = Path.Combine(Disco.Pasta, sub); Directory.CreateDirectory(p); Process.Start(new ProcessStartInfo(p) { UseShellExecute = true })?.Dispose(); }, "Não foi possível abrir a pasta");

        void Adicionar(object o, RoutedEventArgs e) => Incluir(null, false);
        void Incluir(string texto, bool nova)
        {
            var d = new Adicionar(texto, nova, lista, nova ? new HashSet<string>() : new HashSet<string>(s.Hosts.Select(h => h.Endereco), StringComparer.OrdinalIgnoreCase)) { Owner = this };
            if (d.ShowDialog() != true) return;
            if (nova) Carregar(d.NomeLista);
            var n = s.Incluir(d.Itens, Sujar);
            Sujar(); Gravar(); ListarNomes(); Remontar();
            Avisar(Plural(n.Count, "destino adicionado", "destinos adicionados"), "Na lista " + lista);
            if (n.Count > 0) { Iniciar(); if (tab.Items.Contains(n[0])) tab.ScrollIntoView(n[0]); }
        }

        void TestarSubnet(object o, RoutedEventArgs e) => Varrer(Rede.SubnetLocal());
        void Varrer(string texto)
        {
            var d = new Subnet(texto) { Owner = this };
            if (d.ShowDialog() != true) return;
            Carregar(d.NomeLista, false);
            s.Varredura = true;
            // testar de novo mantém os feitos e traz de volta, no lugar certo, os endereços removidos
            s.Incluir(d.Itens, Sujar);
            var pos = d.Itens.Select((x, i) => new { x.Endereco, i }).ToDictionary(x => x.Endereco, x => x.i);
            var ordem = s.Hosts.OrderBy(h => pos.TryGetValue(h.Endereco, out var i) ? i : int.MaxValue).ToList();
            s.Hosts.Clear(); s.Hosts.AddRange(ordem);
            Sujar(); Gravar(); ListarNomes();
            carregando = true; fOn.IsChecked = true; kOcultar.IsChecked = cfg.OcultarFeitos = false; carregando = false;
            Remontar(); Iniciar();
            resta = Math.Max(4, cfg.Falhas); Barra();
        }

        // ---- teste ----
        bool Rodando => parar != null;
        void Alternar(object o, RoutedEventArgs e) { if (Rodando) Parar(); else Iniciar(); }
        void Parar() { parar?.Cancel(); parar = null; Barra(); }
        void DefinirResta() => resta = cfg.Pacotes == 0 ? 0 : Math.Max(cfg.Pacotes, cfg.Falhas);   // menos que isso não decide quem está offline
        void Iniciar()
        {
            if (s.Hosts.Count == 0) { Incluir(null, false); return; }
            parar?.Cancel();
            var p = parar = new CancellationTokenSource();
            DefinirResta(); log = null;
            Observar(Ciclo(s, p, ciclo)); Barra();
        }
        async void Observar(Task t) { ciclo = t; await t; }
        async Task Ciclo(Sessao q, CancellationTokenSource p, Task anterior)
        {
            try { await anterior; } catch (Exception) { }    // já relatado pela execução anterior
            try
            {
                while (!p.IsCancellationRequested)
                {
                    var t = Stopwatch.StartNew();
                    var m = await q.Rodar();
                    if (q != s) return;
                    Rodada(m);
                    if (p.IsCancellationRequested) return;
                    if (resta > 0 && --resta == 0)
                    {
                        Parar();
                        Avisar("Rodada concluída", $"{q.Hosts.Count(h => h.Online)} online, {q.Hosts.Count(h => h.Fora)} offline",
                            q.Varredura && q.Hosts.Any(h => h.Online) && q.Hosts.Any(h => h.Fora) ? "Remover offline" : null, () => Remover(q.Hosts.Where(h => h.Fora).ToList()));
                        return;
                    }
                    var espera = cfg.Intervalo * 1000 - (int)t.ElapsedMilliseconds;
                    if (espera > 0) try { await Task.Delay(espera, p.Token); } catch (OperationCanceledException) { }
                }
            }
            finally { if (parar == p) Parar(); }
        }
        void Rodada(List<Mudanca> m)
        {
            // endereço vazio de uma subnet não é notícia
            var notas = s.Varredura ? m.Where(x => x.De != Estado.Testando || x.Para != Estado.Offline).ToList() : m;
            foreach (var x in notas) registro.Insert(0, x);
            while (registro.Count > 5000) registro.RemoveAt(registro.Count - 1);
            logVazio.Visibility = registro.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Anotar(notas);
            foreach (var h in s.Hosts) h.Avisar();
            if (Chave() != chave || (m.Count > 0 && tab.Columns.Any(c => c.SortDirection != null))) Remontar(); else Barra();
            Desenho.Redesenhar();
            Detalhe();
            mini?.Atualizar(s);
            var voltou = m.Where(x => x.Ligou).ToList(); var caiu = m.Where(x => x.Queda).ToList();
            if (cfg.AvisarVolta && voltou.Count > 0) AvisarMudanca(voltou, voltou[0].Voltou ? "voltou a responder" : "ficou online", "ficaram online");
            if (cfg.AvisarQueda && caiu.Count > 0) AvisarMudanca(caiu, "caiu", "caíram");
        }
        void Anotar(List<Mudanca> m)
        {
            if (!cfg.GravarLog) return;
            int r = s.Rodada - 1; var hora = s.Tempos[r % Host.N].ToString("yyyy-MM-dd HH:mm:ss");
            var l = (cfg.LogTudo
                ? s.Hosts.Where(h => !float.IsNaN(h.Valor(r))).Select(h => Leitor.LinhaCsv(hora, h.Nome, h.Endereco, h.IpTexto, h.Valor(r) < 0 ? h.Motivo : h.Valor(r).ToString("0.#") + " ms"))
                : m.Select(x => Leitor.LinhaCsv(hora, x.Nome, x.Endereco, x.H.IpTexto, x.Texto))).ToList();
            if (l.Count == 0) return;
            if (log == null) log = Disco.NomeLog(lista);
            if (!Tentar(() => Disco.Anotar(log, l), "O log parou de ser gravado")) { cfg.GravarLog = false; DataContext = null; DataContext = cfg; }
            PainelLog();
        }
        void MudarModo(object o, SelectionChangedEventArgs e) { if (carregando) return; cfg.Pacotes = int.Parse((string)cModo.SelectedValue); DefinirResta(); }
        void MudarPorta(object o, SelectionChangedEventArgs e)
        {
            if (carregando) return;
            cfg.Porta = int.Parse((string)cPorta.SelectedValue);
            foreach (var h in s.Hosts) { h.PortaAberta = null; h.Avisar(); }
            Barra();
        }

        // ---- tabela ----
        /// <summary>Com grupos, a DataGrid calcula as larguras uma vez só, e no mínimo se abriu vazia. Reaplicar cada largura refaz a conta e mantém o ajuste do usuário.</summary>
        void AjustarColunas() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
        {
            if (tab.IsVisible) foreach (var c in tab.Columns) c.Width = new DataGridLength(c.Width.Value, c.Width.UnitType);
        }));
        bool Passa(Host h)
        {
            var q = tBusca.Text.Trim();
            bool Tem(string t) => t.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
            return (fOn.IsChecked == true ? h.Online : fOff.IsChecked != true || h.Fora) && !(cfg.OcultarFeitos && h.Feito)
                && (q == "" || Tem(h.Nome) || Tem(h.Endereco) || Tem(h.IpTexto) || Tem(h.Grupo.Nome));
        }
        string Chave() => fTodos.IsChecked == true && !cfg.OcultarFeitos ? "" : string.Join(",", s.Hosts.Select((h, i) => Passa(h) ? i : -1).Where(i => i >= 0));
        void Filtrar(object o, RoutedEventArgs e) { if (carregando) return; cfg.OcultarFeitos = kOcultar.IsChecked == true; Remontar(); }
        void Remontar() { if (carregando) return; chave = Chave(); vista.Refresh(); Barra(); }

        void Ordenar(object o, DataGridSortingEventArgs e)
        {
            e.Handled = true;
            var d = e.Column.SortDirection; string k = e.Column.SortMemberPath;
            foreach (var c in tab.Columns) c.SortDirection = null;
            // crescente, decrescente e de volta à ordem da lista
            e.Column.SortDirection = d == null ? ListSortDirection.Ascending : d == ListSortDirection.Ascending ? ListSortDirection.Descending : (ListSortDirection?)null;
            vista.CustomSort = e.Column.SortDirection == null ? null : new Ordem(s, k, e.Column.SortDirection == ListSortDirection.Descending ? -1 : 1);
        }
        class Ordem : IComparer
        {
            readonly Sessao s; readonly string k; readonly int sinal; Dictionary<Host, int> pos = new Dictionary<Host, int>(); Dictionary<Grupo, int> grupos;
            public Ordem(Sessao s, string k, int sinal) { this.s = s; this.k = k; this.sinal = sinal; }
            void Indexar()
            {
                pos = s.Hosts.Select((h, i) => new { h, i }).ToDictionary(x => x.h, x => x.i);
                grupos = s.Hosts.Select(h => h.Grupo).Distinct().Select((g, i) => new { g, i }).ToDictionary(x => x.g, x => x.i);
            }
            public int Compare(object x, object y)
            {
                Host a = (Host)x, b = (Host)y;
                if (!pos.ContainsKey(a) || !pos.ContainsKey(b)) Indexar();
                int c = grupos[a.Grupo].CompareTo(grupos[b.Grupo]); if (c != 0) return c;
                c = k == "nome" ? string.Compare(a.Nome, b.Nome, StringComparison.CurrentCultureIgnoreCase) : V(a).CompareTo(V(b));
                return c != 0 ? c * sinal : pos[a].CompareTo(pos[b]);
            }
            double V(Host h)
            {
                var e = h.Medir();
                switch (k)
                {
                    case "estado": return h.Caiu ? 0 : h.St == Estado.Offline ? 1 : h.St == Estado.SemRota ? 2 : h.St == Estado.Testando ? 3 : h.St == Estado.Online ? 4 : 5;
                    case "porta": return h.PortaTexto == "aberta" ? 0 : h.PortaFechada ? 1 : 2;
                    case "perda": return e.Ok == 0 ? 1e9 : e.Perda;
                    case "media": return e.Ok == 0 ? 1e9 : e.Med;
                    default: var v = h.Valor(s.Rodada - 1); return v >= 0 ? v : 1e9;
                }
            }
        }

        List<Host> Selecionados => vista.Cast<Host>().Where(new HashSet<Host>(tab.SelectedItems.Cast<Host>()).Contains).ToList();
        List<Host> Alvo() => tab.SelectedItems.Count > 1 ? Selecionados : vista.Cast<Host>().ToList();
        static string Plural(int n, string um, string varios) => n + " " + (n == 1 ? um : varios);
        static string Nomes(List<Host> l) => l.Count == 1 ? l[0].Nome : l.Count + " destinos";

        void Barra()
        {
            if (carregando) return;
            int on = s.Hosts.Count(h => h.Online), n = s.Hosts.Count, sel = tab.SelectedItems.Count, vis = vista.Count;
            fTodos.Content = "Todos " + n; fOn.Content = "Online " + on; fOff.Content = "Offline " + s.Hosts.Count(h => h.Fora);
            bCopiar.Content = "Copiar " + (sel > 1 ? sel + " selecionados" : Plural(vis, "endereço", "endereços")); bCopiar.IsEnabled = vis > 0;
            bAcoes.Content = sel > 1 ? $"Ações ({sel})" : "Ações"; bAcoes.IsEnabled = sel > 0;
            bRodar.Content = Rodando ? "Parar" : "Testar";
            foreach (var g in s.Hosts.GroupBy(h => h.Grupo)) g.Key.Info = $"{g.Count(h => h.Online)} de {g.Count()} online";
            colPorta.Visibility = cfg.Porta > 0 ? Visibility.Visible : Visibility.Collapsed; colPorta.Header = "Porta " + cfg.Porta;
            sTexto.Text = (Rodando ? resta > 0 ? Plural(resta, "resposta restante", "respostas restantes") : cfg.Intervalo == 1 ? "Testando a cada segundo" : $"Testando a cada {cfg.Intervalo} segundos" : "Parado")
                + $", {s.Hosts.Count(h => h.Feito)} de {n} feitos";
            Title = n == 0 ? "Sonda" : $"{on} de {n} online, Sonda";
            vazio.Visibility = vis == 0 ? Visibility.Visible : Visibility.Collapsed; tab.Visibility = vis == 0 ? Visibility.Hidden : Visibility.Visible;
            vazioT.Text = n == 0 ? "Esta lista está vazia" : "Nenhum destino com esse filtro";
            vazioS.Text = n == 0 ? "Cole nomes ou IPs com Ctrl+V, ou solte aqui um CSV, um TXT ou uma lista do PingInfoView" : "Mude a busca, o estado ou mostre os feitos";
            if (n > 0 && s.Varredura && on == 0 && fOn.IsChecked == true)
            {
                vazioT.Text = Rodando ? "Testando a subnet" : "Ninguém respondeu";
                vazioS.Text = Rodando ? "Quem responder aparece aqui" : "Confira a subnet. PCs com o ping bloqueado no firewall também não aparecem.";
            }
            bVazio.Content = n == 0 ? "Adicionar destinos" : "Limpar filtros";
        }
        void AcaoVazio(object o, RoutedEventArgs e) { if (s.Hosts.Count == 0) Incluir(null, false); else LimparFiltros(); }
        void LimparFiltros() { carregando = true; tBusca.Text = ""; fTodos.IsChecked = true; kOcultar.IsChecked = cfg.OcultarFeitos = false; carregando = false; Remontar(); }
        void CabecalhoAgora() => colAgora.Header = Host.Cursor is int r ? s.Tempos[r % Host.N].ToString("HH:mm:ss") : "Agora";

        void Copiar(object o, RoutedEventArgs e) { var l = Alvo(); Colar(string.Join("\r\n", l.Select(h => h.Endereco)), Plural(l.Count, "endereço copiado", "endereços copiados"), "Um por linha"); }
        void CopiarCsv(object o, RoutedEventArgs e) { var l = Alvo(); Colar(s.Csv(l), "CSV copiado", Plural(l.Count, "destino", "destinos") + " com estado e medições"); }
        void Colar(string t, string titulo, string sub)
        {
            if (t == "") { Avisar("Nada para copiar", "Nenhum destino na seleção"); return; }
            try { Clipboard.SetDataObject(t, true); Avisar(titulo, sub); }
            catch (System.Runtime.InteropServices.ExternalException) { Avisar("Não foi possível copiar", "Outro programa está usando a área de transferência"); }
        }

        // ---- menu ----
        void BotaoDireito(object o, MouseButtonEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d != null && !(d is DataGridRow)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            if (d is DataGridRow r && !r.IsSelected) { tab.UnselectAll(); r.IsSelected = true; }
        }
        void AbrirMenu(object o, ContextMenuEventArgs e) { if (!Menu(tab.ContextMenu)) e.Handled = true; }
        void Acoes(object o, RoutedEventArgs e)
        {
            var m = new ContextMenu { PlacementTarget = bAcoes, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4 };
            if (Menu(m)) m.IsOpen = true;
        }
        bool Menu(ContextMenu m)
        {
            var l = Selecionados; if (l.Count == 0) return false;
            m.Items.Clear();
            void It(string t, Action a, string atalho = "", bool ok = true) { var i = new MenuItem { Header = new TextBlock { Text = t }, InputGestureText = atalho, IsEnabled = ok }; AutomationProperties.SetName(i, t); i.Click += (_, __) => a(); m.Items.Add(i); }
            m.Items.Add(new MenuItem { Header = new TextBlock { Text = Nomes(l), FontSize = 13 }, IsEnabled = false });
            foreach (var c in comandos.Where(c => c.Nome.Trim() != "" && c.Linha.Trim() != "")) It(c.Nome, () => Executar(c, l));
            m.Items.Add(new Separator());
            var off = l.Where(h => h.Fora).ToList(); var liga = off.Where(h => h.Mac != "").ToList();
            It("Ligar pela rede", () => Ligar(liga), off.Count == 0 ? "Já online" : liga.Count == 0 ? "MAC desconhecido" : liga.Count < l.Count ? $"{liga.Count} de {l.Count}" : "", liga.Count > 0);
            m.Items.Add(new Separator());
            It("Copiar nomes", () => Colar(string.Join("\r\n", l.Select(h => h.Nome)), Plural(l.Count, "nome copiado", "nomes copiados"), "Um por linha"));
            It("Copiar IPs", () => { var ips = l.Where(h => h.Ip != null).Select(h => h.IpTexto).ToList(); Colar(string.Join("\r\n", ips), Plural(ips.Count, "IP copiado", "IPs copiados"), "Um por linha"); });
            m.Items.Add(new Separator());
            bool falta = l.Any(h => !h.Feito), ativo = l.Any(h => !h.Pausado);
            It(falta ? "Marcar como feito" : "Desmarcar feito", () => { foreach (var h in l) h.Feito = falta; Remontar(); });
            It(ativo ? "Pausar" : "Retomar", () => Pausar(l, ativo));
            It("Remover da lista", () => Remover(l), "Del");
            return true;
        }
        void Executar(Comando c, List<Host> l)
        {
            var r = l.Where(h => (h.Ip != null || !c.Linha.Contains("{ip}")) && (h.Mac != "" || !c.Linha.Contains("{mac}"))).ToList();
            if (r.Count == 0) { Avisar("Nada para abrir", "Falta o IP ou o MAC dos selecionados"); return; }
            if (r.Count > 3 && MessageBox.Show(this, $"Abrir \"{c.Nome}\" para {r.Count} destinos? Cada um abre a própria janela.", "Sonda", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            foreach (var h in r)
                try { Process.Start(Rede.Montar(c.Linha, h))?.Dispose(); }
                catch (Exception e) when (e is Win32Exception || e is InvalidOperationException || e is FileNotFoundException) { Avisar("Não foi possível abrir " + c.Nome, e.Message); return; }
        }
        async void Ligar(List<Host> l)
        {
            try { await Task.Run(() => { foreach (var h in l) Rede.Ligar(h.Mac); }); }
            catch (Exception e) when (e is System.Net.Sockets.SocketException || e is InvalidOperationException) { Avisar("Não foi possível enviar o pedido", e.Message); return; }
            Avisar("Pedido para ligar enviado", Nomes(l) + (cfg.AvisarVolta ? ". Você será avisado quando responder." : ""));
            if (!Rodando || resta > 0) { cModo.SelectedIndex = 0; if (!Rodando) Iniciar(); }
        }
        void Pausar(List<Host> l, bool p) { foreach (var h in l) { h.Pausado = p; h.Mudar(p ? Estado.Pausado : Estado.Testando); h.Falhas = 0; h.Avisar(); } Remontar(); Detalhe(); }
        void PausarUm(object o, RoutedEventArgs e) { if (Atual is Host h) Pausar(new List<Host> { h }, !h.Pausado); }
        void RemoverSel(object o, RoutedEventArgs e) => Remover(Selecionados);
        void Remover(List<Host> l)
        {
            if (l.Count == 0) return;
            var antes = s.Hosts.ToList(); var pais = antes.ToDictionary(h => h, h => h.Pai); var fora = new HashSet<Host>(l);
            s.Hosts.RemoveAll(fora.Contains);
            foreach (var h in s.Hosts) if (h.Pai != null && fora.Contains(h.Pai)) h.Pai = null;
            Sujar(); Remontar();
            Avisar(Nomes(l) + (l.Count > 1 ? " removidos" : " removido"), "Saiu desta lista", "Desfazer", () =>
            {
                var novos = s.Hosts.Except(antes).ToList();
                var enderecos = new HashSet<string>(novos.Select(h => h.Endereco), StringComparer.OrdinalIgnoreCase);
                s.Hosts.Clear(); s.Hosts.AddRange(antes.Where(h => !enderecos.Contains(h.Endereco))); s.Hosts.AddRange(novos);
                foreach (var h in antes.Except(l)) if (pais[h] != null && fora.Contains(pais[h]) && h.Pai == null && !Sessao.Abaixo(pais[h], h)) h.Pai = pais[h];
                Sujar(); Remontar();
            });
        }

        // ---- detalhes ----
        Host Atual => tab.SelectedItems.Count == 1 ? tab.SelectedItem as Host : null;
        void Selecionou(object o, SelectionChangedEventArgs e) { if (e.OriginalSource != tab || s == null) return; e.Handled = true; Barra(); Detalhe(true); }
        void FecharDetalhe(object o, RoutedEventArgs e) => tab.UnselectAll();
        void MontarFatos()
        {
            for (int i = 0; i < 4; i++) fatos.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 0 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++) fatos.RowDefinitions.Add(new RowDefinition { Height = new GridLength(23) });
            void F(string n, int l, int c, bool largo = false)
            {
                var r = new TextBlock { Text = n, Style = (Style)FindResource("Suave"), Margin = new Thickness(c > 0 ? 24 : 0, 0, 8, 0) };
                var v = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, FontSize = 13 };
                if (largo) { v.FontFamily = (FontFamily)FindResource("Mono"); Grid.SetColumnSpan(v, 3); }
                Grid.SetRow(r, l); Grid.SetRow(v, l); Grid.SetColumn(r, c); Grid.SetColumn(v, c + 1); fatos.Children.Add(r); fatos.Children.Add(v); fato[n] = v;
            }
            F("Mínima", 0, 0); F("Máxima", 0, 2); F("Jitter", 1, 0); F("Perda", 1, 2); F("IP", 2, 0, true); F("MAC", 3, 0, true);
        }
        static string Dur(TimeSpan t) => t.TotalMinutes < 1 ? (int)t.TotalSeconds + " s" : t.TotalHours < 1 ? $"{t.Minutes} min {t.Seconds} s" : $"{(int)t.TotalHours} h {t.Minutes} min";
        void Detalhe(bool trocou = false)
        {
            var h = Atual; det.Visibility = h == null ? Visibility.Collapsed : Visibility.Visible;
            if (h == null) return;
            graf.Host = h; dNome.Text = h.Nome; dEnd.Text = h.Nome == h.Endereco ? "" : h.Endereco;
            dVal.Text = Host.Cursor == null && !h.Online ? h.EstadoTexto : h.Agora == "–" && h.SoPorta ? "Só porta" : h.Agora;
            dSub.Text = Host.Cursor is int r ? s.Tempos[r % Host.N].ToString("HH:mm:ss") : (h.MotivoTexto != "" ? h.MotivoTexto + " há " : h.Online ? "Online há " : "Há ") + Dur(DateTime.Now - h.Desde);
            var e = h.Medir(); string M(float v) => e.Ok == 0 ? "–" : Host.Ms(v);
            fato["Mínima"].Text = M(e.Min); fato["Máxima"].Text = M(e.Max); fato["Jitter"].Text = e.Ok < 2 ? "–" : e.Jit.ToString("0.0") + " ms"; fato["Perda"].Text = e.Ok == 0 ? "–" : e.Perda.ToString("0.#") + "%";
            fato["IP"].Text = h.Ip == null ? "Desconhecido" : h.IpTexto; fato["MAC"].Text = h.Mac == "" ? "Desconhecido" : h.Mac;
            dPausa.Content = h.Pausado ? "Retomar" : "Pausar";
            if (trocou) Pais(h, h.Pai == null ? new Host[0] : new[] { h.Pai });
        }
        static readonly Host Nenhum = new Host { Nome = "Nenhum" };
        void Pais(Host h, IEnumerable<Host> l) { var a = carregando; carregando = true; dPai.ItemsSource = new[] { Nenhum }.Concat(l).ToList(); dPai.SelectedItem = h.Pai ?? Nenhum; carregando = a; }
        void AbrirPais(object o, EventArgs e) { if (Atual is Host h) Pais(h, s.Hosts.Where(x => !Sessao.Abaixo(x, h))); }
        void MudarPai(object o, SelectionChangedEventArgs e) { e.Handled = true; if (carregando || !(Atual is Host h) || !(dPai.SelectedItem is Host p)) return; h.Pai = p == Nenhum ? null : p; Sujar(); }

        // ---- registro e opções ----
        void TrocarAba(object o, RoutedEventArgs e)
        {
            if (vOpc == null || !IsInitialized) return;
            Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
            vTeste.Visibility = V(aTeste.IsChecked == true); vLog.Visibility = V(aLog.IsChecked == true); vOpc.Visibility = V(aOpc.IsChecked == true);
            PainelLog(); SalvarConfig(); Barra();
        }
        void PainelLog() { logArq.Visibility = cfg.GravarLog ? Visibility.Visible : Visibility.Collapsed; logNome.Text = log ?? "Será criado na primeira gravação"; }
        void MudarLog(object o, RoutedEventArgs e) { PainelLog(); SalvarConfig(); }
        void AbrirPastaLog(object o, RoutedEventArgs e) => AbrirPasta("logs");
        void CopiarLog(object o, RoutedEventArgs e) => Colar(registro.Count == 0 ? "" : "quando;destino;endereco;resultado\r\n" + string.Concat(registro.Reverse().Select(x => Leitor.LinhaCsv(x.Quando.ToString("yyyy-MM-dd HH:mm:ss"), x.Nome, x.Endereco, x.Texto) + "\r\n")), "Registro copiado", Plural(registro.Count, "mudança", "mudanças"));
        void Numero(object o, KeyboardFocusChangedEventArgs e) { var b = ((TextBox)o).GetBindingExpression(TextBox.TextProperty); b.UpdateSource(); cfg.Validar(); b.UpdateTarget(); SalvarConfig(); }
        void NovoCmd(object o, RoutedEventArgs e) { comandos.Add(new Comando()); bCmd.IsEnabled = comandos.Count < 10; }
        void RemoverCmd(object o, RoutedEventArgs e) { comandos.Remove((Comando)((FrameworkElement)o).DataContext); bCmd.IsEnabled = comandos.Count < 10; }
        void SalvarConfig()
        {
            if (carregando) return;
            cfg.Comandos = comandos.Where(c => c.Nome.Trim() != "" || c.Linha.Trim() != "").ToList();
            Tentar(() => Disco.Salvar(cfg), "Não foi possível salvar as opções");
        }

        // ---- avisos ----
        void AvisarMudanca(List<Mudanca> m, string um, string varios)
        {
            var h = m[0].H; string t = m.Count > 1 ? $"{m.Count} destinos {varios}" : h.Nome + " " + um, sub = m.Count > 1 ? string.Join(", ", m.Take(6).Select(x => x.Nome)) + (m.Count > 6 ? "…" : "") : h.IpTexto != "" ? h.IpTexto : h.Endereco;
            Avisar(t, sub, "Ver", () => Ir(h));
            if (cfg.Som) SystemSounds.Asterisk.Play();
            if (IsActive) return;
            if (bandeja == null)
            {
                bandeja = new System.Windows.Forms.NotifyIcon { Text = "Sonda", Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location) };
                bandeja.BalloonTipClicked += (_, __) => aoClicarBandeja?.Invoke();
                bandeja.Click += (_, __) => Trazer();
            }
            aoClicarBandeja = () => Ir(h);
            bandeja.Visible = true; bandeja.ShowBalloonTip(5000, t, sub, System.Windows.Forms.ToolTipIcon.None);
        }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); if (bandeja != null) bandeja.Visible = false; }
        void Trazer() { mini?.Close(); Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }
        public void Ir(Host h)
        {
            Trazer(); if (!s.Hosts.Contains(h)) return;
            aTeste.IsChecked = true; h.Grupo.Aberto = true; LimparFiltros();
            tab.UnselectAll(); tab.SelectedItem = h; tab.UpdateLayout(); tab.ScrollIntoView(h); tab.Focus();
        }
        void Avisar(string titulo, string sub, string acao = null, Action fazer = null)
        {
            var d = new DockPanel(); var b = new Border { Background = Tema.Cor("Cartao"), BorderBrush = Tema.Cor("Contorno"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 12, 12), Margin = new Thickness(0, 8, 0, 0), Child = d };
            if (acao != null) { var k = new Button { Content = acao, Margin = new Thickness(12, 0, 0, 0) }; DockPanel.SetDock(k, Dock.Right); k.Click += (_, __) => { avisos.Children.Remove(b); fazer(); }; d.Children.Add(k); }
            var t = new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }; AutomationProperties.SetName(t, titulo + ". " + sub); AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
            d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { t, new TextBlock { Text = sub, Style = (Style)FindResource("Suave"), TextWrapping = TextWrapping.Wrap } } });
            avisos.Children.Add(b); while (avisos.Children.Count > 3) avisos.Children.RemoveAt(0);
            UIElementAutomationPeer.CreatePeerForElement(t)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            var r = new DispatcherTimer { Interval = TimeSpan.FromSeconds(acao == null ? 4 : 8) }; r.Tick += (_, __) => { if (b.IsMouseOver || b.IsKeyboardFocusWithin) return; r.Stop(); avisos.Children.Remove(b); }; r.Start();
        }

        // ---- janela ----
        void Minimizar(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void Maximizar(object o, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void Fechar(object o, RoutedEventArgs e) => Close();
        void Compacto(object o, RoutedEventArgs e)
        {
            mini = new Mini(this); mini.Closed += (_, __) => { mini = null; if (!fechando) { Show(); Activate(); } };
            mini.Atualizar(s); mini.Show(); Hide();
        }
        bool fechando;
        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            Gravar();
            if (sujo && MessageBox.Show(this, "A lista não pôde ser salva. Fechar mesmo assim e perder as últimas mudanças?", "Sonda", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { e.Cancel = true; return; }
            fechando = true; parar?.Cancel();
            var r = RestoreBounds; if (!r.IsEmpty) { cfg.Largura = r.Width; cfg.Altura = r.Height; }
            SalvarConfig(); bandeja?.Dispose();
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, texto = Keyboard.FocusedElement is TextBox, teste = aTeste.IsChecked == true;
            if (e.Key == Key.F5) Alternar(null, null);
            else if (ctrl && e.Key == Key.F && teste) { tBusca.Focus(); tBusca.SelectAll(); }
            else if (ctrl && e.Key == Key.V && !texto) { string t = null; try { t = Clipboard.ContainsFileDropList() ? LerArquivo(Clipboard.GetFileDropList()[0]) : Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException) { } if (string.IsNullOrWhiteSpace(t)) return; if (System.Text.RegularExpressions.Regex.IsMatch(t.Trim(), "^[0-9.]+/[0-9]{1,2}$")) Varrer(t.Trim()); else Incluir(t, false); }
            else if (ctrl && e.Key == Key.C && tab.IsKeyboardFocusWithin) { var l = Selecionados; Colar(string.Join("\r\n", l.Select(h => h.Endereco)), Plural(l.Count, "endereço copiado", "endereços copiados"), "Um por linha"); }
            else if (e.Key == Key.Delete && tab.IsKeyboardFocusWithin) Remover(Selecionados);
            else if (e.Key == Key.Escape && teste && texto && tBusca.Text != "") tBusca.Text = "";
            else if (e.Key == Key.Escape && teste && !(Keyboard.FocusedElement is ComboBoxItem || Keyboard.FocusedElement is ComboBox) && tab.SelectedItems.Count > 0) tab.UnselectAll();
            else return;
            e.Handled = true;
        }
        string LerArquivo(string arq)
        {
            string t = null;
            Tentar(() => { if (new FileInfo(arq).Length > 5_000_000) throw new IOException("O limite é 5 MB"); t = Leitor.Decodificar(File.ReadAllBytes(arq)); }, "Não foi possível abrir o arquivo");
            return t;
        }
        protected override void OnDragOver(DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
        protected override void OnDrop(DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] f) || f.Length == 0) return;
            var t = LerArquivo(f[0]); if (t != null) Dispatcher.BeginInvoke((Action)(() => Incluir(t, false)));
        }
    }

    /// <summary>Janela pequena, sempre visível, com quem está online e ainda não foi feito.</summary>
    class Mini : Window
    {
        readonly TextBlock titulo = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        readonly ListBox itens = new ListBox { DisplayMemberPath = "Nome", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(0, 12, 0, 8) };
        string antes;
        public Mini(MainWindow dona)
        {
            Title = "Sonda"; Width = 280; Height = 360; MinWidth = 220; MinHeight = 200; Topmost = true; ShowInTaskbar = true; Icon = dona.Icon; WindowStyle = WindowStyle.ToolWindow;
            Left = SystemParameters.WorkArea.Right - 296; Top = SystemParameters.WorkArea.Bottom - 376;
            FontFamily = dona.FontFamily; FontSize = 14; SetResourceReference(BackgroundProperty, "Fundo"); SetResourceReference(ForegroundProperty, "Texto"); itens.SetResourceReference(ForegroundProperty, "Texto");
            var voltar = new Button { Content = "Restaurar" }; voltar.Click += (_, __) => Close(); DockPanel.SetDock(voltar, Dock.Right);
            var topo = new DockPanel { Children = { voltar, titulo } }; DockPanel.SetDock(topo, Dock.Top);
            var pe = new TextBlock { Text = "Online e ainda não feitos", Style = (Style)FindResource("Suave") }; DockPanel.SetDock(pe, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(16), Children = { topo, pe, itens } };
            itens.MouseDoubleClick += (_, __) => { if (itens.SelectedItem is Host h) dona.Ir(h); };
            SourceInitialized += (_, __) => Tema.Moldura(this);
        }
        public void Atualizar(Sessao s)
        {
            titulo.Text = $"{s.Hosts.Count(h => h.Online)} de {s.Hosts.Count} online";
            var l = s.Hosts.Where(h => h.Online && !h.Feito).ToList(); var k = string.Join("\n", l.Select(h => h.Endereco));
            if (k == antes) return; antes = k; itens.ItemsSource = l;
        }
    }
}
