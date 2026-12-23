using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Sonda;

static class Testes
{
    static int falhas;
    static void Ok(bool c, string o) { if (!c) falhas++; Console.WriteLine((c ? "ok    " : "FALHA ") + o); }
    static string R(string t)
    {
        var r = Leitor.Ler(t);
        return string.Join(" ", r.Itens.Select(i => $"[{i.Nome}|{i.Endereco}|{i.Tipo}|{i.Grupo}|{i.Mac}|{i.Pai}]")) + string.Concat(r.Erros.Select(e => $" E{e.Linha}:{e.Motivo}"));
    }
    static void Igual(string t, string esp) { var r = R(t); Ok(r == esp, t.Replace("\n", "⏎") + (r == esp ? "" : "\n   veio " + r + "\n   era  " + esp)); }

    static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Igual("8.8.8.8 DNS\n# c\nPC-A\n300.1.1.1", "[DNS|8.8.8.8|Icmp|||] [PC-A|PC-A|Icmp|||] E4:IP inválido");
        Igual("10.0.0.0/30 LAN\n10.0.0.1-2", "[LAN 1|10.0.0.1|Icmp|||] [LAN 2|10.0.0.2|Icmp|||] [10.0.0.1|10.0.0.1|Icmp|||] [10.0.0.2|10.0.0.2|Icmp|||]");
        Igual("10.0.0.0/8", " E1:Faixa grande demais, use /22 ou menor");
        Igual("255.255.255.254-255", "[255.255.255.254|255.255.255.254|Icmp|||] [255.255.255.255|255.255.255.255|Icmp|||]");
        Igual("10.0.0.9-3", " E1:O fim da faixa vem antes do início");
        Igual("ip,nome\n1.1.1.1,\"A, B\"", "[A, B|1.1.1.1|Icmp|||]");
        Igual("nome;ip;mac;depende de\nA;10.0.0.1;d8:9e:f3:00:11:22;SW", "[A|10.0.0.1|Icmp||D8-9E-F3-00-11-22|SW]");
        Igual("Loja 1;10.1.1.1;G", "[Loja 1|10.1.1.1|Icmp|G||]");
        Igual("Group: Sala 1\n192.168.0.1 PC01, mesa\n192.168.1.30:443 Web\n\nGroup: Sala 2\n192.168.0.10 PC10", "[PC01, mesa|192.168.0.1|Icmp|Sala 1||] [Web|192.168.1.30:443|Tcp|Sala 1||] [PC10|192.168.0.10|Icmp|Sala 2||]");
        Igual("192.168.0.1:80 192.168.0.2:443", "[192.168.0.1:80|192.168.0.1:80|Tcp|||] [192.168.0.2:443|192.168.0.2:443|Tcp|||]");
        Igual("[2001:db8::1]:80 v6\n::1\nsrv:99999", "[v6|[2001:db8::1]:80|Tcp|||] [::1|::1|Icmp|||] E3:Porta ou servidor inválido");
        Igual("010.0.0.1", "[10.0.0.1|10.0.0.1|Icmp|||]");
        Igual("a&calc", " E1:Endereço não reconhecido");

        string Sub(string t) { var l = Leitor.Subnet(t, out var rede, out var erro); return erro ?? $"{rede} {l.Count} {l[0].Endereco} {l.Last().Endereco}"; }
        foreach (var t in new[] {
            ("192.168.1.57/24", "192.168.1.0/24 254 192.168.1.1 192.168.1.254"), (" 10.0.3.9/22 ", "10.0.0.0/22 1022 10.0.0.1 10.0.3.254"),
            ("10.0.0.5/32", "10.0.0.5/32 1 10.0.0.5 10.0.0.5"), ("255.255.255.255/31", "255.255.255.254/31 2 255.255.255.254 255.255.255.255"),
            ("192.168.1.0", "Falta o tamanho, por exemplo 192.168.1.0/24"), ("10.0.0.0/16", "Faixa grande demais, use /22 ou menor"),
            ("10.0.0.0/33", "Faixa inválida"), ("192.168.1.300/24", "Faixa inválida"), ("", "Use o formato 192.168.1.0/24") })
            Ok(Sub(t.Item1) == t.Item2, "subnet \"" + t.Item1 + "\": " + Sub(t.Item1));

        // listas: gravar e ler de volta sem perder nada
        Disco.Pasta = Path.Combine(Path.GetTempPath(), "sonda-teste-" + Guid.NewGuid().ToString("N"));
        var s = new Sessao(new Config().Validar());
        s.Incluir(Leitor.Ler("endereco;nome;grupo;depende de;mac;feito\n10.0.0.1;Roteador;Filial;;;\n10.0.0.2;\"#2; \"\"caixa\"\"\";=Filial;Roteador;D8-9E-F3-00-11-22;sim").Itens, null);
        Disco.SalvarLista("Teste ção", s.Hosts);
        var s2 = new Sessao(s.Cfg); s2.Incluir(Disco.LerLista("Teste ção"), null);
        var c = s2.Hosts[1];
        Ok(c.Nome == "#2; \"caixa\"" && c.Grupo.Nome == "=Filial" && c.Pai == s2.Hosts[0] && c.Mac == "D8-9E-F3-00-11-22" && c.Feito, "lista ida e volta");
        Ok(s2.Incluir(Leitor.Ler("10.0.0.1").Itens, null).Count == 0, "ignora repetido");
        Ok(s2.Csv(s2.Hosts).Contains("'=Filial"), "CSV exportado neutraliza fórmula");
        Ok(Disco.ErroNome("a/b") != null && Disco.ErroNome("nul") != null && Disco.ErroNome("..") != null && Disco.ErroNome("PCs do RH") == null, "nome de lista");
        File.WriteAllText(Path.Combine(Disco.Pasta, "sonda.json"), "{quebrado");
        Ok(Disco.LerConfig().Falhas == 2 && File.Exists(Path.Combine(Disco.Pasta, "sonda.json.invalido")), "config inválida é preservada e volta ao padrão");
        Directory.Delete(Disco.Pasta, true);

        // estados: queda do pai agrupa os filhos, mesmo com perda solta anterior no filho
        var h = s2.Hosts; Host.S = s2;
        List<Mudanca> P(float a, float b) => s2.Registrar(DateTime.Now, new Dictionary<Host, Sessao.Res> { [h[0]] = new Sessao.Res { Ms = a }, [h[1]] = new Sessao.Res { Ms = b } });
        P(1, 5); P(1, -1); var m1 = P(-1, -1); var m2 = P(-1, -1);
        Ok(m1.Count == 0 && m2.Count == 2 && m2[0].Queda && h[1].St == Estado.SemRota, "queda agrupada pela causa");
        var m3 = P(2, 4);
        Ok(m3.Count == 2 && m3.All(x => x.Ligou && x.Texto == "Voltou a responder"), "volta");
        for (int i = 0; i < 300; i++) P(2, 4);
        Ok(h[0].Medir().Qtd == Host.N && h[0].Medir().Perda == 0 && h[0].Valor(s2.Rodada - Host.N) == 2 && float.IsNaN(h[0].Valor(s2.Rodada - Host.N - 1)), "histórico circular");
        Ok(Sessao.Abaixo(h[1], h[0]) && !Sessao.Abaixo(h[0], h[1]), "ciclo de dependência detectável");

        var pi = Rede.Montar("powershell.exe -NoExit -Command Enter-PSSession {nome}", new Host { Endereco = "PC-A" });
        Ok(pi.FileName == "powershell.exe" && pi.Arguments.EndsWith("Enter-PSSession PC-A"), "comando");
        Ok(Rede.Montar("\"C:\\Program Files\\x.exe\" {mac}", new Host { Endereco = "a", Mac = "M" }).FileName == "C:\\Program Files\\x.exe", "comando entre aspas");
        var mg = Rede.PacoteMagico("01-02-03-04-05-06"); Ok(mg.Length == 102 && mg[5] == 255 && mg[6] == 1 && mg[101] == 6, "pacote Wake-on-LAN");

        // rede de verdade, só no próprio computador
        var porta = new TcpListener(IPAddress.Loopback, 0); porta.Start(); int n = ((IPEndPoint)porta.LocalEndpoint).Port;
        var s4 = new Sessao(new Config { Falhas = 1, Porta = n }.Validar()); Host.S = s4;
        s4.Incluir(Leitor.Ler($"127.0.0.1\n127.0.0.1:{n}\n127.0.0.1:1\nnao-existe.invalid\nlocalhost").Itens, null);
        s4.Rodar().Wait(); s4.Rodar().Wait();
        for (int i = 0; i < 15 && s4.Hosts[3].St == Estado.Testando; i++) s4.Rodar().Wait();
        var e = s4.Hosts; porta.Stop();
        Ok(e[0].Online && e[0].PortaTexto == "aberta", "ping local e porta aberta");
        Ok(e[1].Online, "TCP aberto"); Ok(e[2].St == Estado.Offline, "TCP fechado: " + e[2].Dica);
        Ok(e[3].St == Estado.Offline && e[3].Motivo == Host.SemDns, "nome inexistente: " + e[3].Dica); Ok(e[4].Online && e[4].IpTexto == "127.0.0.1", "nome resolvido");

        var s5 = new Sessao(new Config().Validar()) { Varredura = true }; s5.Incluir(Leitor.Subnet("127.0.0.1/32", out _, out _), null);
        for (int i = 0; i < 10 && s5.Hosts[0].Nome == "127.0.0.1"; i++) s5.Rodar().Wait();
        Ok(s5.Hosts[0].Online && s5.Hosts[0].Nome != "127.0.0.1" && s5.Hosts[0].Endereco == "127.0.0.1", "subnet busca o nome de quem responde");
        Ok(Rede.SubnetLocal() == "" || Leitor.Subnet(Rede.SubnetLocal(), out _, out _) != null, "subnet deste PC é válida");

        Console.WriteLine(falhas == 0 ? "\nTudo certo" : "\n" + falhas + " falha(s)");
        return falhas;
    }
}
