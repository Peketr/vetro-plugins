# Experimental Samsung Soundbar Volume Bar

**Experimental.** With the TV's sound on a soundbar on HDMI ARC/eARC, the remote's **Vol +, Vol − and Mute** go to the soundbar over
HDMI-CEC, and a Vetro-style volume bar shows the soundbar's own level instead of Samsung's bar. With the sound anywhere else (TV speakers,
Bluetooth, optical) or with the screen off, nothing changes: the keys go to Samsung as usual.

**Tested on:** a Samsung S95B (Tizen 6.5, firmware 1720.7) with a Samsung HW-Q-Series soundbar on HDMI 3, Vetro 0.7.1: Vol +/−/Mute with
the bar shown and Samsung's bar kept away, both styles (Modern and Classic) on all four edges, and Vol/Mute with the screen off (Samsung's
path). No other TV or soundbar has been tried; the CEC frames and the level key were found on that TV.

## How it works

`index.js` writes a small .NET helper (`soundbar-overlay.dll`, the `.cs` files in this folder) and its pictures out of `helper-bin.js`,
then starts it as root in its own systemd unit (`vetro-soundbar-overlay`) with the TV's own `/usr/bin/dotnet`. systemd restarts it after
a crash; the Shard verifies the process at startup and every 15 seconds, and retries startup after failures or a root-agent reconnect.
The helper:

- **claims** `XF86AudioRaiseVolume`, `XF86AudioLowerVolume` and `XF86AudioMute` at the compositor (`elm_win_keygrab_set`, exclusive),
  only while the sound output is the soundbar (sound-manager speaker selection 2) and the screen is on. It checks once a second;
- for **each claimed key**, writes the CEC *User Control Pressed* / *Released* frames to `/dev/micom-cec` (Vol up `03 05 44 41`, down
  `03 05 44 42`, mute `03 05 44 43`, then `02 05 45`), reads the soundbar's level from vconf `memory/multiscreen/volumeinfo_receiver` and
  draws the bar in its own notification-layer window that never takes focus or input;
- keeps **Samsung's bar away** by bind-mounting `/usr/bin/true` over `volume-app` (in pid 1's mount namespace) while it sends Vol itself,
  and gives it back otherwise;
- with the **screen off** (vconf `memory/pm/state` 3), a refused claim or a failed CEC write, gives the claim and `volume-app` back and
  passes the key to Samsung (`input_keyevent`).

The page and the helper talk over a FIFO in the Shard's folder (`bin/keys.fifo`, 0600, owned by Vetro's service user): `show` and `quit`.

## Set up

1. Install it and switch it on.
2. **Vetro UI → Volume bar: off.** While it is on, Vetro takes the three keys before the compositor sees them. No Remapper rule may use
   Vol +, Vol − or Mute either.
3. Set the TV's sound output to the soundbar. On the **Soundbar** page, **Key claim** then shows **held**.
4. *Show the bar now* draws the bar with the soundbar's level; *Show the log* shows the helper's last 200 lines.

Settings: **Style** (Modern: Vetro UI's 2024+ bar with the soundbar's name under it; Classic: Vetro UI's earlier glass pill),
**Bar position** (left, right, top, bottom) and the **Name under Modern Bar** (may be left empty).

## Permissions

`exec`: the helper has to run as root to claim keys at the compositor, write to `/dev/micom-cec` and swap `volume-app`.

## Commands it runs

From `index.js` (through `ctx.execute`):

| Command | Why |
| --- | --- |
| `systemd-run --unit=vetro-soundbar-overlay --collect -p Restart=always … /usr/bin/dotnet soundbar-overlay.dll …` (`setsid nohup` if systemd-run fails) | starts the helper in its own unit, so it outlives Vetro's agent at standby and systemd restarts it after a crash |
| `cat bin/overlay.pid`, `/proc/<pid>/cmdline` check | verifies the helper at startup and every 15 seconds; missing processes are restarted |
| `echo quit > bin/keys.fifo`, `systemctl stop vetro-soundbar-overlay`, `kill -9` of the pid in `bin/overlay.pid` (only if its cmdline names `soundbar-overlay`), `rm -f` of the FIFO, pid and state files | stops the helper on stop, restart and a settings change |
| `nsenter -t 1 -m umount /usr/apps/org.tizen.volume-app/bin/volume-app` (while it is mounted), then `kill` of a waiting `app_launcher -f org.tizen.volume-app` if `volume-app` is not running | gives Samsung's volume bar back when the Shard stops, even if the helper died |

From the helper (`Program.cs`, `Receiver.cs`, as root):

| Command | Why |
| --- | --- |
| `nsenter -t 1 -m mount --bind /usr/bin/true /usr/apps/org.tizen.volume-app/bin/volume-app`, `killall volume-app` | hides Samsung's bar while the helper sends Vol itself |
| the `umount` / `app_launcher` lines above | gives it back (another output, screen off, claim given back, exit) |
| `/usr/bin/input_keyevent XF86AudioRaiseVolume` / `XF86AudioLowerVolume` / `XF86AudioMute` | passes a claimed key on to Samsung when the helper does not handle it |

It also writes the CEC frames above to `/dev/micom-cec` and reads the vconf keys `memory/multiscreen/volumeinfo_receiver` and
`memory/pm/state`.

## The helper

A bundle holds text only, so the helper (built from the `.cs` files here with `helpers/soundbar-cec/SoundbarOverlay.csproj`, .NET SDK
10.0.404, netcoreapp3.1) and its 12 pictures (`helpers/soundbar-cec/res`) are carried as base64 in `helper-bin.js`. CI rebuilds the DLL
and fails unless `helper-bin.js` and the `.vplugin` hold it and the pictures byte for byte (`node scripts/build-soundbar-cec-helper.cjs --check`).

- `soundbar-overlay.dll` SHA-256: `3e3bf59fd0f11f1d2b832dcb4fa854347404b52aa8473c423e1cedcdf9936b8c`

Nothing is downloaded.

## Network

None.

## Data it keeps

Its own `config.json` (style, bar position, name) and, in its folder's `bin/`: the helper and pictures, the FIFO, a pid file, the key
claim's state and the helper's log (`overlay.log`). `shard.log` holds the Shard's own lines.

## Known limits

- If the compositor refuses the claim (**Key claim: refused …**), the keys stay with Samsung.
- TVs that centre a 1920-wide UI on a wider output may draw the bar off its edge.
- The helper is a second dotnet process: about 25–40 MB of RAM.
