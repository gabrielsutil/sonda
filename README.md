# Sonda

A portable Windows app that pings multiple PCs at once and shows which ones are online, for example before applying updates. It is a single executable for Windows 10 and 11, with no installation and no administrator rights required. Inspired by PingInfoView, but not affiliated with it.

The app interface is in Brazilian Portuguese.

- Add targets from text, IP ranges, CSV or a PingInfoView list
- Test a whole subnet, such as `192.168.1.0/24`, and see only the hosts that answered
- Ping, TCP port and HTTP checks, with the reason for each failure
- Lists, groups and dependencies between hosts
- Right-click commands and Wake-on-LAN
- Optional logging and CSV export

## Usage

Download `Sonda.exe` from [Releases](https://github.com/gabrielsutil/sonda/releases), put it in a folder of your own and open it. The app keeps its files next to the executable: `sonda.json` (options), `listas\*.csv` (host lists) and, if logging is on, `logs\`. To remove the app, delete the folder.

Command line: `Sonda.exe --lista "HR" --rodada 4 --porta 5985 --csv output.csv`

| Option | Meaning |
|---|---|
| `--lista` | Name of a saved list |
| `--arquivo` | File with the targets, such as `pcs.csv`; use it instead of `--lista` |
| `--rodada` | Number of ping rounds (default: 4) |
| `--porta` | TCP port to test as well |
| `--csv` | Output file (required) |

Exit codes: 0 all hosts online, 1 at least one host offline, 2 error.

The executable is not signed yet. Smart App Control in Windows 11 blocks unsigned programs.

## Building

    dotnet build src -c Release        # creates src/bin/Release/net48/Sonda.exe
    dotnet run --project testes        # core checks

To test on a PC with Smart App Control turned on, build both projects, enable Windows Sandbox and open `vm\sonda.wsb`. The results are saved in `vm\saida\`. The paths in the `.wsb` file are absolute, so change them to match your folder.

To release a version, change `Version` in `src/Sonda.csproj` and push the matching tag, such as `v0.1.0`.

## Privacy

Sonda only communicates with the hosts you add and with the DNS configured in Windows, to resolve their names. It does not send statistics or any data to third parties.

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

## License

[MIT](LICENSE)
