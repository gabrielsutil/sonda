using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sonda
{
    /// <summary>Pede uma subnet, como 192.168.1.0/24, e mostra o que será testado.</summary>
    class Subnet : Window
    {
        readonly TextBox campo = new TextBox { FontFamily = (FontFamily)Application.Current.FindResource("Mono"), Tag = "192.168.1.0/24" };
        readonly TextBlock nota = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 40, Margin = new Thickness(0, 8, 0, 0) };
        readonly Button ok = new Button { Style = (Style)Application.Current.FindResource("Primario"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        public List<Item> Itens;
        public string NomeLista;

        public Subnet(string texto)
        {
            Title = "Testar subnet"; Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; UseLayoutRounding = true;
            FontFamily = (FontFamily)FindResource("Fonte"); FontSize = 14; SetResourceReference(BackgroundProperty, "Fundo"); SetResourceReference(ForegroundProperty, "Texto");
            AutomationProperties.SetName(campo, "Subnet"); AutomationProperties.SetLiveSetting(nota, AutomationLiveSetting.Polite);
            campo.TextChanged += (_, __) => Ver();
            ok.Click += (_, __) => DialogResult = true;
            var botoes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { new Button { Content = "Cancelar", IsCancel = true }, ok } };
            Content = new StackPanel { Margin = new Thickness(24), Children = { new TextBlock { Text = "Subnet", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) }, campo, nota, botoes } };
            SourceInitialized += (_, __) => Tema.Moldura(this);
            Loaded += (_, __) => { campo.Focus(); campo.SelectAll(); };
            campo.Text = texto; Ver();
        }

        void Ver()
        {
            Itens = Leitor.Subnet(campo.Text, out var rede, out var erro);
            NomeLista = rede?.Replace('/', '_');     // o nome da lista também é nome de arquivo
            nota.Text = erro ?? $"{Itens[0].Endereco} a {Itens[Itens.Count - 1].Endereco}. " + (File.Exists(Disco.Arquivo(NomeLista)) ? "A lista desta subnet será testada de novo." : "Cria uma lista só para esta subnet.");
            nota.SetResourceReference(TextBlock.ForegroundProperty, erro == null ? "Texto2" : "QuedaTexto");
            ok.IsEnabled = erro == null;
            ok.Content = erro != null ? "Testar" : $"Testar {Itens.Count} {(Itens.Count == 1 ? "endereço" : "endereços")}";
        }
    }
}
