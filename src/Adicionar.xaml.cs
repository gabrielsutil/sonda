using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Sonda
{
    public partial class Adicionar : Window
    {
        class Linha { public string Nome { get; set; } public string Endereco { get; set; } public string Nota { get; set; } }

        readonly bool nova; readonly HashSet<string> ja;
        Dictionary<string, int> escolhas; string colunas; bool pronto;
        public List<Item> Itens = new List<Item>();
        public string NomeLista => tNome.Text.Trim();

        public Adicionar(string texto, bool nova, string lista, HashSet<string> ja)
        {
            this.nova = nova; this.ja = ja;
            InitializeComponent();
            Title = nova ? "Nova lista" : "Adicionar a " + lista;
            rNome.Text = nova ? "Nome da lista" : "Grupo"; AutomationProperties.SetName(tNome, rNome.Text);
            if (nova) { var n = Disco.Nomes(); int k = 1; while (n.Contains("Lista " + k, StringComparer.OrdinalIgnoreCase)) k++; tNome.Text = "Lista " + k; } else tNome.Tag = "Opcional";
            SourceInitialized += (_, __) => Tema.Moldura(this);
            Loaded += (_, __) => tTexto.Focus();
            pronto = true; tTexto.Text = texto ?? ""; Ver();
        }

        void MudouTexto(object o, TextChangedEventArgs e) { if (pronto) Ver(); }
        void Mudou(object o, TextChangedEventArgs e) { if (pronto) Ver(); }

        void Ver()
        {
            var r = Leitor.Ler(tTexto.Text);
            var cols = r.Colunas == null ? null : string.Join("\n", r.Colunas);
            if (cols != colunas) { colunas = cols; escolhas = null; Mapear(r); }
            if (escolhas != null) r = Leitor.Ler(tTexto.Text, escolhas);

            var vistos = new HashSet<string>(ja, StringComparer.OrdinalIgnoreCase); Itens = new List<Item>(); int rep = 0;
            var linhas = r.Erros.Select(e => new Linha { Nome = "Linha " + e.Linha, Endereco = e.Texto, Nota = e.Motivo }).ToList();
            foreach (var x in r.Itens)
            {
                if (!nova && x.Grupo == "") x.Grupo = tNome.Text.Trim();
                bool novo = vistos.Add(x.Endereco);
                if (novo) Itens.Add(x); else rep++;
                linhas.Add(new Linha { Nome = x.Nome, Endereco = x.Endereco, Nota = novo ? x.Grupo : "Repetido, será ignorado" });
            }
            previa.ItemsSource = linhas;
            rPrevia.Text = "Prévia" + (r.Erros.Count > 0 ? $", {r.Erros.Count} com problema" : "") + (rep > 0 ? $", {rep} repetidos" : "");
            var erro = !nova ? null : Disco.ErroNome(NomeLista) ?? (File.Exists(Disco.Arquivo(NomeLista)) ? "Já existe uma lista com esse nome" : null);
            eNome.Text = erro ?? "";
            bOk.Content = Itens.Count == 0 ? "Adicionar" : $"Adicionar {Itens.Count} {(Itens.Count == 1 ? "destino" : "destinos")}"; bOk.IsEnabled = Itens.Count > 0 && erro == null;
        }

        void Mapear(Leitura r)
        {
            mapa.Children.Clear();
            if (r.Colunas == null || r.Colunas.Length < 2) return;
            var rotulos = new Dictionary<string, string> { ["addr"] = "Endereço", ["name"] = "Nome", ["group"] = "Grupo", ["mac"] = "MAC" };
            var inicial = new Dictionary<string, int>(r.Mapa);
            foreach (var k in rotulos)
            {
                var c = new ComboBox { ItemsSource = (k.Key == "addr" ? new string[0] : new[] { "Não usar" }).Concat(r.Colunas).ToList() };
                int desloca = k.Key == "addr" ? 0 : 1; c.SelectedIndex = inicial[k.Key] + desloca; AutomationProperties.SetName(c, "Coluna de " + k.Value);
                c.SelectionChanged += (_, __) => { if (c.SelectedIndex < 0) return; escolhas = escolhas ?? new Dictionary<string, int>(inicial); escolhas[k.Key] = c.SelectedIndex - desloca; Ver(); };
                mapa.Children.Add(new StackPanel { Margin = new Thickness(4, 0, 4, 0), Children = { new TextBlock { Text = k.Value, Style = (Style)FindResource("Suave"), Margin = new Thickness(0, 0, 0, 4) }, c } });
            }
        }

        void Abrir(object o, RoutedEventArgs e)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Listas (*.csv;*.txt;*.tsv)|*.csv;*.txt;*.tsv|Todos os arquivos|*.*" };
            if (d.ShowDialog(this) == true) Carregar(d.FileName);
        }
        void Carregar(string arq)
        {
            try { if (new FileInfo(arq).Length > 5_000_000) throw new IOException("O limite é 5 MB"); tTexto.Text = Leitor.Decodificar(File.ReadAllBytes(arq)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { MessageBox.Show(this, e.Message, "Não foi possível abrir o arquivo", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        // o campo de texto trata o arrasto antes da janela, por isso Preview
        protected override void OnPreviewDragOver(DragEventArgs e) { if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return; e.Effects = DragDropEffects.Copy; e.Handled = true; }
        protected override void OnPreviewDrop(DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) { e.Handled = true; Carregar(f[0]); } }
        void Ok(object o, RoutedEventArgs e) => DialogResult = true;
    }
}
