using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Sonda
{
    public enum Tipo { Icmp, Tcp, Http }

    public class Item
    {
        public string Nome = "", Endereco = "", Grupo = "", Pai = "", Mac = "";
        public Tipo Tipo;
        public bool Feito;
        public string TipoTexto => Tipo.ToString().ToUpperInvariant();
    }

    public class Erro { public int Linha; public string Texto, Motivo; }

    public class Leitura
    {
        public List<Item> Itens = new List<Item>();
        public List<Erro> Erros = new List<Erro>();
        public string[] Colunas;               // null quando o texto não é CSV
        public Dictionary<string, int> Mapa;   // campo -> índice da coluna, -1 sem coluna
    }

    /// <summary>Interpreta texto livre, CSV e listas do PingInfoView.</summary>
    public static class Leitor
    {
        const int MaxFaixa = 1024;
        const RegexOptions IC = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        static readonly Dictionary<string, Regex> Cabecalho = new Dictionary<string, Regex>
        {
            ["addr"] = new Regex(@"^(endere[cç]o|ip|host|hostname|address|destino|url|servidor|computador|computer)$", IC),
            ["name"] = new Regex(@"^(nome|name|descri[cç][aã]o|description|label|r[oó]tulo)$", IC),
            ["group"] = new Regex(@"^(grupo|group|local|site|unidade|categoria|setor)$", IC),
            ["parent"] = new Regex(@"^(depende(\s+de)?|depende_de|pai|parent|gateway)$", IC),
            ["mac"] = new Regex(@"^(mac|mac[ _]address|endere[cç]o[ _]mac)$", IC),
            ["done"] = new Regex(@"^(feito|done)$", IC),
        };

        static bool Ip4(string s, out uint n)
        {
            n = 0;
            if (!Regex.IsMatch(s, @"^[0-9]{1,3}(\.[0-9]{1,3}){3}$")) return false;
            foreach (var p in s.Split('.')) { var v = uint.Parse(p); if (v > 255) return false; n = n * 256 + v; }
            return true;
        }
        static string Texto(uint n) => $"{n >> 24}.{(n >> 16) & 255}.{(n >> 8) & 255}.{n & 255}";
        static bool Ip6(string s) => s.Contains(":") && Regex.IsMatch(s, @"^[0-9a-fA-F:.]+$")
            && IPAddress.TryParse(s, out var a) && a.AddressFamily == AddressFamily.InterNetworkV6;
        internal static bool NomeOk(string s) => s.Length <= 253 && !Regex.IsMatch(s, @"^[0-9.]+$")
            && Regex.IsMatch(s, @"^[a-z0-9_]([a-z0-9_-]*[a-z0-9_])?(\.[a-z0-9_]([a-z0-9_-]*[a-z0-9_])?)*\.?$", IC);
        static bool PortaOk(string s) => int.TryParse(s, out var p) && p > 0 && p < 65536;

        static Item Um(string a, Tipo t = Tipo.Icmp) => new Item { Endereco = a, Tipo = t };

        /// <summary>Um endereço ou faixa vira um ou mais itens; devolve null e o motivo quando não reconhece.</summary>
        public static List<Item> Expandir(string a, out string erro)
        {
            erro = null;
            Match m;
            if (Regex.IsMatch(a, "^https?://", IC))
            {
                if (Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Host != "") return new List<Item> { Um(a, Tipo.Http) };
                erro = "URL inválida"; return null;
            }
            if ((m = Regex.Match(a, @"^([0-9.]+)/([0-9]{1,2})$")).Success)
            {
                var bits = int.Parse(m.Groups[2].Value);
                if (!Ip4(m.Groups[1].Value, out var n) || bits > 32) { erro = "Faixa inválida"; return null; }
                long tam = 1L << (32 - bits);
                if (tam > MaxFaixa) { erro = "Faixa grande demais, use /22 ou menor"; return null; }
                long b = n / tam * tam, ini = tam > 2 ? 1 : 0, fim = tam > 2 ? tam - 1 : tam;
                var l = new List<Item>();
                for (var i = ini; i < fim; i++) l.Add(Um(Texto((uint)(b + i))));
                return l;
            }
            if ((m = Regex.Match(a, @"^([0-9.]+)-([0-9.]+)$")).Success)
            {
                string i = m.Groups[1].Value, f = m.Groups[2].Value;
                if (!f.Contains(".")) f = Regex.Replace(i, "[0-9]+$", f);
                if (!Ip4(i, out var x) || !Ip4(f, out var y)) { erro = "Faixa inválida"; return null; }
                if (y < x) { erro = "O fim da faixa vem antes do início"; return null; }
                if (y - x >= MaxFaixa) { erro = "Faixa com mais de 1024 endereços"; return null; }
                var l = new List<Item>();
                for (long k = x; k <= y; k++) l.Add(Um(Texto((uint)k)));
                return l;
            }
            if (Ip4(a, out var ip)) return new List<Item> { Um(Texto(ip)) };
            if (Ip6(a) || NomeOk(a)) return new List<Item> { Um(a) };
            if ((m = Regex.Match(a, @"^\[(.+)\]:([0-9]+)$")).Success && Ip6(m.Groups[1].Value) && PortaOk(m.Groups[2].Value))
                return new List<Item> { Um(a, Tipo.Tcp) };
            if ((m = Regex.Match(a, @"^(?:tcp://)?([^:\[\]]+):([0-9]+)$", IC)).Success)
            {
                string h = m.Groups[1].Value;
                if ((Ip4(h, out _) || NomeOk(h)) && PortaOk(m.Groups[2].Value)) return new List<Item> { Um(h + ":" + m.Groups[2].Value, Tipo.Tcp) };
                erro = "Porta ou servidor inválido"; return null;
            }
            erro = Regex.IsMatch(a, "^[0-9.]+$") ? "IP inválido" : "Endereço não reconhecido";
            return null;
        }
        /// <summary>Endereços de uma subnet; "rede" sai normalizada, como 192.168.1.0/24 para 192.168.1.57/24.</summary>
        public static List<Item> Subnet(string t, out string rede, out string erro)
        {
            rede = null; t = t.Trim();
            var m = Regex.Match(t, @"^([0-9.]+)/([0-9]{1,2})$");
            if (!m.Success) { erro = Ip4(t, out _) ? $"Falta o tamanho, por exemplo {t}/24" : "Use o formato 192.168.1.0/24"; return null; }
            var l = Expandir(t, out erro);
            if (l == null) return null;
            Ip4(m.Groups[1].Value, out var n);
            int bits = int.Parse(m.Groups[2].Value); long tam = 1L << (32 - bits);
            rede = Texto((uint)(n / tam * tam)) + "/" + bits;
            foreach (var x in l) x.Nome = x.Endereco;
            return l;
        }
        static bool Vale(string a) => Expandir(a, out _) != null;

        public static string Mac(string t)
        {
            var h = Regex.Replace(t ?? "", "[^0-9a-fA-F]", "").ToUpperInvariant();
            return h.Length == 12 ? string.Join("-", Enumerable.Range(0, 6).Select(i => h.Substring(i * 2, 2))) : "";
        }

        static string[] Celulas(string l, char d)
        {
            var o = new List<string>(); var c = new StringBuilder(); bool q = false;
            for (int i = 0; i < l.Length; i++)
            {
                char x = l[i];
                if (q) { if (x == '"') { if (i + 1 < l.Length && l[i + 1] == '"') { c.Append('"'); i++; } else q = false; } else c.Append(x); }
                else if (x == '"' && c.ToString().Trim() == "") { q = true; c.Clear(); }
                else if (x == d) { o.Add(c.ToString().Trim()); c.Clear(); }
                else c.Append(x);
            }
            o.Add(c.ToString().Trim());
            return o.ToArray();
        }

        class Linha { public int N; public string T, G, A = "", Nome = "", Pai = "", Mac = ""; public bool Feito; public string[] C; }

        public static Leitura Ler(string texto, Dictionary<string, int> mapa = null)
        {
            var res = new Leitura();
            var linhas = new List<Linha>();
            string grupo = ""; bool agrupado = false; int n = 0;
            foreach (var bruta in texto.TrimStart('\uFEFF').Split('\n'))
            {
                n++;
                var t = bruta.Trim();
                if (t == "" || t[0] == '#') continue;
                var g = Regex.Match(t, @"^gr(?:oup|upo)\s*:\s*(.*)$", IC);   // linha de grupo do PingInfoView
                if (g.Success) { grupo = g.Groups[1].Value.Trim(); agrupado = true; }
                else linhas.Add(new Linha { N = n, T = t, G = grupo });
            }
            if (linhas.Count == 0) return res;

            var prim = linhas[0].T;
            char d = new[] { '\t', ';', ',' }.FirstOrDefault(x => prim.IndexOf(x) >= 0);
            // "10.0.0.1 Servidor, sala 2" é endereço e descrição, não CSV
            var tk = Regex.Split(prim, @"\s")[0];
            if (d != 0 && d != '\t' && (agrupado || (tk.IndexOfAny(new[] { '.', ':' }) >= 0 && tk.IndexOf(d) < 0 && Vale(tk)))) d = '\0';

            var saida = new List<Linha>();
            if (d != 0)
            {
                foreach (var l in linhas) l.C = Celulas(l.T, d);
                var c0 = linhas[0].C;
                var auto = Cabecalho.ToDictionary(k => k.Key, k => Array.FindIndex(c0, c => k.Value.IsMatch(c)));
                bool Endereco(string c) => c.IndexOfAny(new[] { '.', ':' }) >= 0 && Vale(c);
                bool cab = auto.Values.Any(i => i >= 0) && !c0.Any(Endereco);
                int larg = linhas.Max(l => l.C.Length);
                if (!cab || auto["addr"] < 0)
                {
                    var amostra = cab && linhas.Count > 1 ? linhas[1].C : c0;
                    auto["addr"] = Math.Max(0, Array.FindIndex(amostra, Endereco));
                    if (!cab)
                    {
                        var resto = Enumerable.Range(0, larg).Where(i => i != auto["addr"]).ToList();
                        auto["name"] = resto.Count > 0 ? resto[0] : -1;
                        auto["group"] = resto.Count > 1 ? resto[1] : -1;
                    }
                }
                if (mapa != null && mapa.Values.All(i => i < larg)) foreach (var k in mapa) auto[k.Key] = k.Value;
                res.Mapa = auto;
                res.Colunas = Enumerable.Range(0, larg).Select(i => cab && i < c0.Length && c0[i] != "" ? c0[i] : "Coluna " + (i + 1)).ToArray();
                foreach (var l in linhas.Skip(cab ? 1 : 0))
                {
                    string V(string k) { var i = auto[k]; return i >= 0 && i < l.C.Length ? l.C[i] : ""; }
                    l.A = V("addr"); l.Nome = V("name"); if (V("group") != "") l.G = V("group");
                    l.Pai = V("parent"); l.Mac = Mac(V("mac"));
                    l.Feito = Regex.IsMatch(V("done"), "^(sim|s|1|x|true|yes)$", IC);
                    saida.Add(l);
                }
            }
            else foreach (var l in linhas)
            {
                var t = Regex.Split(l.T, @"\s+");
                if (t.Length > 1 && t.All(k => k.Contains(".") && Vale(k)))
                    saida.AddRange(t.Select(a => new Linha { N = l.N, A = a, G = l.G }));
                else { l.A = t[0]; l.Nome = l.T.Substring(t[0].Length).Trim(); saida.Add(l); }
            }

            foreach (var l in saida)
            {
                var e = Expandir(l.A, out var erro);
                if (e == null) { res.Erros.Add(new Erro { Linha = l.N, Texto = l.A == "" ? "(vazio)" : l.A, Motivo = erro }); continue; }
                foreach (var x in e)
                {
                    x.Nome = l.Nome == "" ? x.Endereco : e.Count > 1 ? l.Nome + " " + x.Endereco.Split('.').Last() : l.Nome;
                    x.Grupo = l.G ?? ""; x.Pai = l.Pai; x.Feito = l.Feito;
                    if (e.Count == 1) x.Mac = l.Mac;
                    res.Itens.Add(x);
                }
            }
            return res;
        }

        /// <summary>Campo de CSV. "planilha" neutraliza fórmulas; nas listas do próprio app isso alteraria o dado.</summary>
        public static string Campo(object v, bool planilha = true)
        {
            var s = Regex.Replace(Convert.ToString(v) ?? "", @"[\r\n]+", " ");
            if (planilha && s != "" && "=+-@".IndexOf(s[0]) >= 0) s = "'" + s;
            return s.IndexOfAny(new[] { ';', '"', ',', '\t' }) >= 0 || s != s.Trim() ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
        public static string LinhaCsv(params object[] v) => string.Join(";", v.Select(x => Campo(x)));

        public static string Decodificar(byte[] b)
        {
            if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(b); }
        }
    }
}
