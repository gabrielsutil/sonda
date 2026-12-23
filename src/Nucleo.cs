using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Sonda
{
    public enum Estado { Testando, Online, Offline, SemRota, Pausado }

    public class Grupo : INotifyPropertyChanged
    {
        public string Nome { get; set; }
        public string Titulo => Nome == "" ? "Sem grupo" : Nome;
        public bool Aberto { get; set; } = true;
        string info = "";
        public string Info { get => info; set { if (info != value) { info = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Info))); } } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class Host : INotifyPropertyChanged
    {
        public const int N = 120;   // respostas guardadas por destino, a janela visível da fita
        public const string SemDns = "Nome não encontrado";

        public string Nome { get; set; } = "";
        public string Endereco { get; set; } = "";
        public Tipo Tipo;
        public Grupo Grupo { get; set; } = new Grupo { Nome = "" };
        public Host Pai;
        public string Mac = "";
        bool feito;
        public bool Feito { get => feito; set { feito = value; Avisar(nameof(Feito)); Sujo?.Invoke(); } }
        public Action Sujo;
        public bool Pausado;

        // medição
        public readonly float[] Hist = Enumerable.Repeat(float.NaN, N).ToArray();   // ms, -1 falha, NaN sem medição
        public int Primeira = -1;      // rodada da primeira resposta
        public IPAddress Ip;
        public string Motivo = "Sem resposta";
        public bool? PortaAberta;
        public Host Gemeo;             // outro nome que aponta para o mesmo IP

        // estado
        public Estado St { get; private set; }
        public int Falhas;
        public bool Visto;
        public DateTime Desde = DateTime.Now;
        public void Mudar(Estado s) { St = s; Desde = DateTime.Now; }

        // usado só pela sonda, uma rodada por vez
        internal Task<IPAddress> Dns; internal DateTime DnsAte; internal Task<string> Reverso;

        public string Servidor => Tipo == Tipo.Http ? new Uri(Endereco).Host.Trim('[', ']')
            : Tipo == Tipo.Tcp ? Endereco.Substring(0, Endereco.LastIndexOf(':')).Trim('[', ']') : Endereco;
        public int PortaTcp => int.Parse(Endereco.Substring(Endereco.LastIndexOf(':') + 1));
        public bool PorNome => Tipo == Tipo.Icmp && !IPAddress.TryParse(Endereco, out _);

        // textos da tabela
        public static Sessao S;         // sessão em exibição
        public static int? Cursor;      // rodada sob o mouse
        public float Valor(int r) => S == null || r < 0 || r <= S.Rodada - 1 - N || r >= S.Rodada ? float.NaN : Hist[r % N];
        public bool Online => St == Estado.Online;
        public bool Fora => St == Estado.Offline || St == Estado.SemRota;
        public bool Caiu => St == Estado.Offline && Visto;
        public bool SoPorta => Online && Tipo == Tipo.Icmp && Primeira < 0;
        public string EstadoTexto => SoPorta ? "Só porta" : St == Estado.SemRota ? "Sem rota" : Caiu ? "Caiu" : St.ToString();
        public string MotivoTexto => St == Estado.Offline ? Motivo : "";
        public string Visual => Caiu ? "Caiu" : St.ToString();
        public string Dica => EstadoTexto + (MotivoTexto == "" ? "" : ": " + MotivoTexto);
        public static string Ms(float v) => float.IsNaN(v) || v < 0 ? "–" : v < 1 ? "<1 ms" : Math.Round(v) + " ms";
        public string Agora => Ms(Valor(Cursor ?? (S?.Rodada ?? 0) - 1));
        public bool Lento => Valor(Cursor ?? (S?.Rodada ?? 0) - 1) > (S?.Cfg.Lento ?? 100);
        public string Media { get { var e = Medir(); return e.Ok == 0 ? "–" : e.Med > 0 && e.Med < 10 ? e.Med.ToString("0.0") + " ms" : Ms(e.Med); } }
        public string Perda { get { var e = Medir(); return e.Ok == 0 ? "–" : e.Perda.ToString("0") + "%"; } }
        public bool PerdaAlta { get { var e = Medir(); return e.Ok > 0 && e.Perda >= 2; } }
        public string PortaTexto => Tipo != Tipo.Icmp || !Online || PortaAberta == null ? "–" : PortaAberta == true ? "aberta" : "fechada";
        public bool PortaFechada => PortaTexto == "fechada";
        public string IpTexto => Ip?.ToString() ?? "";
        public string Sub => Gemeo != null ? IpTexto + " repetido" : Nome == Endereco ? (IpTexto == Endereco ? "" : IpTexto) : Endereco;
        public bool Repetido => Gemeo != null;
        public string SubDica => Gemeo != null ? $"{Nome} e {Gemeo.Nome} apontam para o mesmo IP. O DNS pode estar desatualizado." : null;

        public struct Medida { public int Qtd, Ok; public float Med, Min, Max, Jit, Perda; }
        public Medida Medir()
        {
            var e = new Medida { Min = float.MaxValue };
            if (S == null) return e;
            float soma = 0, jit = 0, ant = float.NaN; int perdas = 0;
            // a perda conta a partir da primeira resposta: tempo desligado não é perda
            for (int r = Math.Max(Math.Max(0, Primeira), S.Rodada - N); r < S.Rodada; r++)
            {
                var v = Hist[r % N];
                if (float.IsNaN(v)) continue;
                e.Qtd++;
                if (v < 0) { perdas++; continue; }
                e.Ok++; soma += v; if (!float.IsNaN(ant)) jit += Math.Abs(v - ant); ant = v;
                e.Min = Math.Min(e.Min, v); e.Max = Math.Max(e.Max, v);
            }
            if (e.Ok > 0) e.Med = soma / e.Ok;
            if (e.Ok > 1) e.Jit = jit / (e.Ok - 1);
            if (e.Qtd > 0) e.Perda = perdas * 100f / e.Qtd;
            return e;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Avisar(string p = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    public class Mudanca
    {
        public Host H; public Estado De, Para; public DateTime Quando; public bool Voltou;
        public string Hora => Quando.ToString("HH:mm:ss");
        public string Nome { get; set; }
        public string Endereco { get; set; }
        public string Texto { get; set; }
        public bool Queda => Para == Estado.Offline && De == Estado.Online;
        public bool Ligou => Para == Estado.Online && (De == Estado.Offline || De == Estado.SemRota);
    }

    public class Comando { public string Nome { get; set; } = ""; public string Linha { get; set; } = ""; }

    public class Config
    {
        public string Lista { get; set; } = "";
        public int Pacotes { get; set; }              // 0 = contínuo
        public int Porta { get; set; }                // 0 = só ping
        public bool OcultarFeitos { get; set; }
        public int Falhas { get; set; } = 2;
        public int Lento { get; set; } = 100;
        public int TempoLimite { get; set; } = 1000;
        public int Intervalo { get; set; } = 1;
        public int Simultaneos { get; set; } = 100;
        public bool Agrupar { get; set; } = true;
        public bool AvisarVolta { get; set; } = true;
        public bool AvisarQueda { get; set; }
        public bool Som { get; set; }
        public bool GravarLog { get; set; }
        public bool LogTudo { get; set; }
        public double Largura { get; set; } = 1240;
        public double Altura { get; set; } = 780;
        public List<Comando> Comandos { get; set; }

        public Config Validar()
        {
            int L(int v, int a, int b) => Math.Max(a, Math.Min(b, v));
            Falhas = L(Falhas, 1, 20); Lento = L(Lento, 1, 5000); TempoLimite = L(TempoLimite, 100, 10000);
            Intervalo = L(Intervalo, 1, 3600); Simultaneos = L(Simultaneos, 1, 500); Pacotes = L(Pacotes, 0, 1000); Porta = L(Porta, 0, 65535);
            Comandos = (Comandos ?? new List<Comando>
            {
                new Comando { Nome = "Área de Trabalho Remota", Linha = "mstsc.exe /v:{ip}" },
                new Comando { Nome = "Abrir disco C$", Linha = @"explorer.exe \\{ip}\C$" },
                new Comando { Nome = "PowerShell remoto", Linha = "powershell.exe -NoExit -Command Enter-PSSession {nome}" },
            }).Where(c => c != null).Take(10).ToList();
            return this;
        }
    }

    /// <summary>Uma lista em teste: mede em rodadas e decide o estado de cada destino.</summary>
    public class Sessao
    {
        public readonly Config Cfg;
        public List<Host> Hosts = new List<Host>();
        public int Rodada;
        public bool Varredura;         // teste de subnet: busca o nome de quem responde e não registra endereço vazio
        public readonly DateTime[] Tempos = new DateTime[Host.N];
        public Sessao(Config c) { Cfg = c; }

        public class Res { public float Ms = -1; public string Motivo = "Sem resposta", Mac, Nome; public IPAddress Ip; public bool? Porta; }

        public async Task<List<Mudanca>> Rodar()
        {
            var alvo = Hosts.Where(h => !h.Pausado).ToList();
            var ini = DateTime.Now; int porta = Cfg.Porta; bool vez = Rodada % 5 == 0;
            using (var vaga = new SemaphoreSlim(Cfg.Simultaneos))
            {
                var res = await Task.WhenAll(alvo.Select(h => Task.Run(async () =>
                {
                    await vaga.WaitAsync().ConfigureAwait(false);
                    try { return await Rede.Testar(h, Cfg.TempoLimite, porta, vez, Varredura).ConfigureAwait(false); }
                    catch (Exception e) { return new Res { Motivo = Rede.Raiz(e).Message }; }
                    finally { vaga.Release(); }
                })));
                return Registrar(ini, alvo.Zip(res, (h, r) => new { h, r }).ToDictionary(x => x.h, x => x.r), porta);
            }
        }

        /// <summary>Grava os resultados da rodada e devolve quem mudou de estado.</summary>
        public List<Mudanca> Registrar(DateTime quando, Dictionary<Host, Res> res, int porta = 0)
        {
            int i = Rodada % Host.N; Tempos[i] = quando;
            foreach (var h in Hosts)
            {
                h.Hist[i] = float.NaN;
                if (h.Pausado || !res.TryGetValue(h, out var r)) continue;
                h.Hist[i] = r.Ms;
                if (r.Ip != null) h.Ip = r.Ip;
                if (r.Ms >= 0) { if (h.Primeira < 0) h.Primeira = Rodada; } else if (r.Ms < 0) h.Motivo = r.Motivo;
                if (porta != Cfg.Porta) h.PortaAberta = null; else if (r.Porta != null) h.PortaAberta = r.Porta;
                if (r.Nome != null && h.Nome == h.Endereco) { h.Nome = r.Nome; h.Sujo?.Invoke(); }
                if (!string.IsNullOrEmpty(r.Mac) && r.Mac != h.Mac) { h.Mac = r.Mac; h.Sujo?.Invoke(); }
            }
            Rodada++;
            var ips = Hosts.Where(h => h.PorNome && h.Ip != null).GroupBy(h => h.Ip.ToString()).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var h in Hosts)
                h.Gemeo = h.PorNome && h.Ip != null ? ips[h.Ip.ToString()].FirstOrDefault(x => !string.Equals(x.Endereco, h.Endereco, StringComparison.OrdinalIgnoreCase)) : null;

            var m = new List<Mudanca>();
            foreach (var h in Hosts.OrderBy(Nivel))
            {
                var v = h.Hist[i]; var st = h.St;
                if (h.Pausado) { st = Estado.Pausado; h.Falhas = 0; }
                else if (float.IsNaN(v)) continue;          // DNS ainda resolvendo ou destino recém-incluído
                else
                {
                    if (st == Estado.Pausado) st = Estado.Testando;
                    if (v >= 0 || (Cfg.Porta > 0 && h.PortaAberta == true)) { h.Falhas = 0; st = Estado.Online; } else h.Falhas++;
                    bool paiFora = h.Pai != null && h.Pai.Fora;
                    // se o pai também está falhando, espera a decisão dele antes de culpar o filho
                    bool espera = Cfg.Agrupar && h.Pai != null && !paiFora && h.Pai.Falhas > 0;
                    if (h.Falhas >= Cfg.Falhas && (st == Estado.Online || st == Estado.Testando) && !espera)
                        st = Cfg.Agrupar && paiFora ? Estado.SemRota : Estado.Offline;
                }
                if (st != h.St)
                {
                    var x = new Mudanca { H = h, De = h.St, Para = st, Quando = quando, Voltou = h.Visto, Nome = h.Nome, Endereco = h.Endereco };
                    h.Mudar(st);
                    x.Texto = st == Estado.Online ? (x.Voltou ? "Voltou a responder" : x.Ligou ? "Ficou online" : "Online")
                        : st == Estado.Offline ? (x.Queda ? "Caiu: " : "Offline: ") + h.Motivo.ToLower()
                        : st == Estado.SemRota ? "Sem rota, depende de " + h.Pai.Nome : st == Estado.Pausado ? "Pausado" : "";
                    if (x.Texto != "") m.Add(x);
                }
                if (st == Estado.Online) h.Visto = true;
            }
            return m;
        }
        static int Nivel(Host h) { int n = 0; for (var p = h.Pai; p != null && n < 50; p = p.Pai) n++; return n; }
        public static bool Abaixo(Host h, Host de) { int n = 0; for (var p = h; p != null && n++ < 50; p = p.Pai) if (p == de) return true; return false; }

        /// <summary>Inclui itens lidos, ignorando repetidos, e liga cada um ao destino do qual depende.</summary>
        public List<Host> Incluir(IEnumerable<Item> itens, Action sujo)
        {
            var ja = new HashSet<string>(Hosts.Select(h => h.Endereco), StringComparer.OrdinalIgnoreCase);
            var grupos = Hosts.Select(h => h.Grupo).Distinct().ToDictionary(g => g.Nome);
            var pares = new List<KeyValuePair<Host, string>>();
            foreach (var x in itens)
            {
                if (!ja.Add(x.Endereco)) continue;
                if (!grupos.TryGetValue(x.Grupo, out var g)) grupos[x.Grupo] = g = new Grupo { Nome = x.Grupo };
                var h = new Host { Nome = x.Nome, Endereco = x.Endereco, Tipo = x.Tipo, Grupo = g, Mac = x.Mac, Feito = x.Feito };
                h.Sujo = sujo;
                if (IPAddress.TryParse(h.Servidor, out var ip)) h.Ip = ip;
                Hosts.Add(h); pares.Add(new KeyValuePair<Host, string>(h, x.Pai));
            }
            bool Igual(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            foreach (var p in pares.Where(p => p.Value != ""))
            {
                var pai = Hosts.FirstOrDefault(h => Igual(h.Endereco, p.Value)) ?? Hosts.FirstOrDefault(h => Igual(h.Nome, p.Value));
                if (pai != null && !Abaixo(pai, p.Key)) p.Key.Pai = pai;
            }
            return pares.Select(p => p.Key).ToList();
        }

        public string Csv(IEnumerable<Host> hs)
        {
            var sb = new StringBuilder("nome;endereco;ip;mac;grupo;estado;motivo;media_ms;perda_pct;porta;feito\r\n");
            foreach (var h in hs)
            {
                var e = h.Medir();
                sb.Append(Leitor.LinhaCsv(h.Nome, h.Endereco, h.IpTexto, h.Mac, h.Grupo.Nome, h.EstadoTexto, h.MotivoTexto,
                    e.Ok > 0 ? e.Med.ToString("0.0") : "", e.Ok > 0 ? e.Perda.ToString("0.0") : "",
                    Cfg.Porta > 0 && h.PortaTexto != "–" ? Cfg.Porta + " " + h.PortaTexto : "", h.Feito ? "sim" : "nao")).Append("\r\n");
            }
            return sb.ToString();
        }
    }

    public static class Rede
    {
        static readonly HttpClient Web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

        public static Exception Raiz(Exception e) { while (e.InnerException != null) e = e.InnerException; return e; }

        public static async Task<Sessao.Res> Testar(Host h, int limite, int porta, bool vez, bool nomear = false)
        {
            var r = new Sessao.Res();
            r.Ip = await Resolver(h, limite).ConfigureAwait(false);
            if (r.Ip == null)
            {
                if (h.Dns.IsCompleted) r.Motivo = Host.SemDns; else r.Ms = float.NaN;
                if (h.Tipo != Tipo.Http) return r;      // com proxy, o HTTP pode funcionar sem DNS local
            }
            if (h.Tipo == Tipo.Http) { await Http(h, r, Math.Max(3000, limite)).ConfigureAwait(false); return r; }
            if (h.Tipo == Tipo.Tcp)
            {
                var t = Stopwatch.StartNew();
                if (await Tcp(r.Ip, h.PortaTcp, limite).ConfigureAwait(false)) r.Ms = (float)t.Elapsed.TotalMilliseconds;
                else r.Motivo = "Porta não respondeu";
                return r;
            }
            using (var p = new Ping())
            {
                var x = await p.SendPingAsync(r.Ip, limite).ConfigureAwait(false);
                if (x.Status == IPStatus.Success) r.Ms = x.RoundtripTime; else r.Motivo = Texto(x.Status);
            }
            // a porta é testada a cada 5 rodadas, ou já se o ping falhou e ela era o único sinal de vida
            if (porta > 0 && (vez || h.PortaAberta == null || (r.Ms < 0 && h.PortaAberta == true)))
                r.Porta = await Tcp(r.Ip, porta, limite).ConfigureAwait(false);
            if (r.Ms >= 0 && (h.Mac == "" || !h.Visto)) r.Mac = Mac(r.Ip);
            if (nomear && h.Nome == h.Endereco && (r.Ms >= 0 || r.Porta == true)) r.Nome = await NomeDe(h, r.Ip, limite).ConfigureAwait(false);
            return r;
        }

        /// <summary>Nome pelo DNS reverso, ou null. Se demorar mais que o limite, a próxima rodada aproveita a mesma consulta.</summary>
        static async Task<string> NomeDe(Host h, IPAddress ip, int limite)
        {
            // thread própria: a consulta bloqueia por segundos e seguraria o pool usado pelos pings
            if (h.Reverso == null) h.Reverso = Task.Factory.StartNew(() =>
            {
                try { var n = Dns.GetHostEntry(ip).HostName; return Leitor.NomeOk(n) ? n : null; }
                catch (SocketException) { return null; }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await Task.WhenAny(h.Reverso, Task.Delay(limite)).ConfigureAwait(false);
            return h.Reverso.IsCompleted ? h.Reverso.Result : null;
        }

        /// <summary>Subnet da placa que tem gateway, para sugerir na tela; vazio se não houver.</summary>
        public static string SubnetLocal()
        {
            var u = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).Select(n => n.GetIPProperties())
                .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(p => p.UnicastAddresses).FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
            if (u == null) return "";
            Leitor.Subnet(u.Address + "/" + (u.PrefixLength < 22 ? 24 : u.PrefixLength), out var rede, out _);   // redes maiores passam do limite
            return rede ?? "";
        }

        static async Task<IPAddress> Resolver(Host h, int limite)
        {
            if (IPAddress.TryParse(h.Servidor, out var fixo)) return fixo;
            if (h.Dns == null || (h.Dns.IsCompleted && DateTime.UtcNow >= h.DnsAte))
            {
                var nome = h.Servidor;
                h.DnsAte = DateTime.MaxValue;
                h.Dns = Task.Run(() =>
                {
                    try { var l = Dns.GetHostAddresses(nome); return l.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? l.FirstOrDefault(); }
                    catch (SocketException) { return null; }
                });
            }
            await Task.WhenAny(h.Dns, Task.Delay(limite)).ConfigureAwait(false);
            if (!h.Dns.IsCompleted) return h.Ip;
            // PC desligado pode voltar com outro IP, então o nome é consultado de novo mais cedo
            if (h.DnsAte == DateTime.MaxValue) h.DnsAte = DateTime.UtcNow.AddSeconds(h.Online ? 60 : 15);
            return h.Dns.Result ?? h.Ip;
        }

        static async Task<bool> Tcp(IPAddress ip, int porta, int limite)
        {
            using (var c = new TcpClient(ip.AddressFamily))
            {
                var t = c.ConnectAsync(ip, porta);
                _ = t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return await Task.WhenAny(t, Task.Delay(limite)).ConfigureAwait(false) == t && t.Status == TaskStatus.RanToCompletion;
            }
        }

        static async Task Http(Host h, Sessao.Res r, int limite)
        {
            r.Ms = -1;
            using (var fim = new CancellationTokenSource(limite))
                try
                {
                    var t = Stopwatch.StartNew();
                    using (await Web.GetAsync(h.Endereco, HttpCompletionOption.ResponseHeadersRead, fim.Token).ConfigureAwait(false))
                        r.Ms = (float)t.Elapsed.TotalMilliseconds;
                }
                catch (OperationCanceledException) { r.Motivo = "Sem resposta"; }
                catch (HttpRequestException e)
                {
                    var w = (e.InnerException as WebException)?.Status;
                    r.Motivo = w == WebExceptionStatus.TrustFailure ? "Certificado inválido" : w == WebExceptionStatus.NameResolutionFailure ? Host.SemDns
                        : w == WebExceptionStatus.SecureChannelFailure ? "Falha no HTTPS" : "Site não respondeu";
                }
        }

        static string Texto(IPStatus s)
        {
            switch (s)
            {
                case IPStatus.TimedOut: return "Sem resposta";
                case IPStatus.DestinationHostUnreachable: return "PC inacessível";
                case IPStatus.DestinationNetworkUnreachable: return "Rede inacessível";
                case IPStatus.DestinationPortUnreachable: case IPStatus.DestinationProhibited: return "Ping bloqueado";
                case IPStatus.TtlExpired: return "Rota em círculo";
                default: return "Falha: " + s;
            }
        }

        [DllImport("iphlpapi.dll")] static extern int SendARP(uint destino, uint origem, byte[] mac, ref int tam);

        static IEnumerable<UnicastIPAddressInformation> Locais() => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
        static uint U(IPAddress a) => BitConverter.ToUInt32(a.GetAddressBytes(), 0);

        static string Mac(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork) return null;
            var a = U(ip);
            if (!Locais().Any(l => { var m = U(l.IPv4Mask); return m != 0 && m != uint.MaxValue && (U(l.Address) & m) == (a & m); })) return null;
            var b = new byte[6]; int t = 6;
            return SendARP(a, 0, b, ref t) == 0 && t == 6 && b.Any(x => x != 0) ? BitConverter.ToString(b) : null;
        }

        public static byte[] PacoteMagico(string mac)
        {
            var m = mac.Split('-').Select(x => byte.Parse(x, NumberStyles.HexNumber)).ToArray();
            return Enumerable.Repeat((byte)255, 6).Concat(Enumerable.Range(0, 16).SelectMany(_ => m)).ToArray();
        }
        /// <summary>Envia o pacote de ligar por todas as placas de rede, no broadcast de cada uma.</summary>
        public static void Ligar(string mac)
        {
            var p = PacoteMagico(mac); int ok = 0; Exception erro = null;
            foreach (var l in Locais())
                try
                {
                    using (var u = new UdpClient(new IPEndPoint(l.Address, 0)) { EnableBroadcast = true })
                    {
                        u.Send(p, p.Length, new IPEndPoint(IPAddress.Broadcast, 9));
                        u.Send(p, p.Length, new IPEndPoint(new IPAddress(BitConverter.GetBytes(U(l.Address) | ~U(l.IPv4Mask))), 9));
                        ok++;
                    }
                }
                catch (SocketException e) { erro = e; }
            if (ok == 0) throw erro ?? new InvalidOperationException("Nenhuma placa de rede ativa");
        }

        /// <summary>Separa programa e argumentos. Os valores vêm do leitor, que só aceita caracteres de endereço.</summary>
        public static ProcessStartInfo Montar(string linha, Host h)
        {
            var c = linha.Trim().Replace("{ip}", h.IpTexto != "" ? h.IpTexto : h.Servidor).Replace("{nome}", h.Servidor).Replace("{mac}", h.Mac);
            var m = Regex.Match(c, "^(?:\"([^\"]+)\"|(\\S+))\\s*(.*)$");
            return new ProcessStartInfo(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, m.Groups[3].Value) { UseShellExecute = true };
        }
    }

    /// <summary>Tudo fica ao lado do executável: sonda.json, listas\ e logs\.</summary>
    public static class Disco
    {
        public static string Pasta = AppDomain.CurrentDomain.BaseDirectory;
        static string Listas => Path.Combine(Pasta, "listas");
        static string Json => Path.Combine(Pasta, "sonda.json");
        public static string Arquivo(string lista) => Path.Combine(Listas, lista + ".csv");

        public static void Gravar(string arq, string texto)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(arq));
            var tmp = arq + ".tmp";
            File.WriteAllText(tmp, texto, new UTF8Encoding(true));
            if (File.Exists(arq)) File.Replace(tmp, arq, null); else File.Move(tmp, arq);
        }
        public static Config LerConfig()
        {
            try { if (File.Exists(Json)) return (new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(Json)) ?? new Config()).Validar(); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { File.Copy(Json, Json + ".invalido", true); }
            return new Config().Validar();
        }
        public static void Salvar(Config c) => Gravar(Json, new JavaScriptSerializer().Serialize(c));

        public static List<string> Nomes() => Directory.Exists(Listas)
            ? Directory.GetFiles(Listas, "*.csv").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList() : new List<string>();
        public static string ErroNome(string n) =>
            string.IsNullOrWhiteSpace(n) ? "Digite um nome" : n.Length > 80 ? "Use até 80 caracteres"
            : n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n.EndsWith(".") ? "Não use \\ / : * ? \" < > | nem ponto no fim"
            : Regex.IsMatch(n, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase) ? "Este nome é reservado pelo Windows" : null;

        // o endereço vem primeiro porque nunca começa com '#', que marcaria a linha como comentário
        public static void SalvarLista(string nome, IEnumerable<Host> hs) => Gravar(Arquivo(nome), "endereco;nome;grupo;depende de;mac;feito\r\n" + string.Concat(hs.Select(h =>
            string.Join(";", new object[] { h.Endereco, h.Nome, h.Grupo.Nome, h.Pai?.Endereco, h.Mac, h.Feito ? "sim" : "" }.Select(v => Leitor.Campo(v, false))) + "\r\n")));
        public static List<Item> LerLista(string nome) => Leitor.Ler(Leitor.Decodificar(File.ReadAllBytes(Arquivo(nome)))).Itens;

        public static string Slug(string s)
        {
            var t = new string(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
            return Regex.Replace(t, "[^A-Za-z0-9]+", "-").Trim('-').ToLowerInvariant();
        }
        public static string NomeLog(string lista) => $@"logs\{DateTime.Now:yyyy-MM-dd_HHmmss}_{Slug(lista)}.csv";
        public static void Anotar(string log, IEnumerable<string> linhas)
        {
            var arq = Path.Combine(Pasta, log);
            Directory.CreateDirectory(Path.GetDirectoryName(arq));
            var novo = !File.Exists(arq);
            using (var w = new StreamWriter(arq, true, new UTF8Encoding(novo)))
            {
                if (novo) w.WriteLine("quando;destino;endereco;ip;resultado");
                foreach (var l in linhas) w.WriteLine(l);
            }
        }
    }
}
