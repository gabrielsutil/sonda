# Sonda

App portátil para Windows que pinga vários PCs de uma vez e mostra quais estão online, por exemplo antes de aplicar atualizações. Um único executável, para Windows 10 e 11, sem instalação e sem administrador. Inspirado no PingInfoView, sem ligação com ele.

- Destinos por texto, faixa de IP, CSV ou lista do PingInfoView
- Ping, porta TCP e HTTP, com o motivo de cada falha
- Listas, grupos e dependências entre hosts
- Comandos do botão direito e ligar pela rede (Wake-on-LAN)
- Log opcional e exportação em CSV

## Usar

Baixe o `Sonda.exe` em [Releases](https://github.com/gabrielsutil/sonda/releases), coloque em uma pasta sua e abra. Ao lado dele ficam `sonda.json` (opções), `listas\*.csv` e, se o log estiver ligado, `logs\`. Para remover, apague a pasta.

Linha de comando: `Sonda.exe --lista "RH" --rodada 4 --porta 5985 --csv saida.csv`, ou `--arquivo pcs.csv` no lugar de `--lista`. Código de saída: 0 todos online, 1 algum offline, 2 erro.

O executável ainda não é assinado. O Controle Inteligente de Aplicativos do Windows 11 bloqueia programas assim.

## Compilar

    dotnet build src -c Release        # gera src/bin/Release/net48/Sonda.exe
    dotnet run --project testes        # verificação do núcleo

Para testar em um PC com o Controle Inteligente de Aplicativos ligado: compile os dois projetos, ative a Área Restrita do Windows e abra `vm\sonda.wsb`. Os resultados ficam em `vm\saida\`. Os caminhos no `.wsb` são absolutos: ajuste para a sua pasta.

Para lançar uma versão, mude `Version` em `src/Sonda.csproj` e envie a tag correspondente, como `v0.1.0`.

## Privacidade

A Sonda só se comunica com os hosts que você adiciona e com o DNS do Windows para resolver os nomes deles. Não envia estatísticas nem dados a terceiros.

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

## Licença

[MIT](LICENSE)
