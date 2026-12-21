# ColorlightJJMPlayer

Desktop player for Colorlight receiving cards. It sends pictures from this computer over Ethernet, without Colorlight’s media player and without a sending card.

## Is this possible?

Yes, for receiving cards that accept the direct PC Ethernet protocol. Colorlight 5A-75B cards are the best documented match, and 5A-75E cards use the same kind of gigabit Ethernet link. A receiving card and a sending card are different devices:

- A **sending card** takes HDMI, DVI, or USB from a computer and drives a wall of receiving cards.
- A **receiving card** sits behind the LED modules and lights the panels.

Older LEDVISION versions could talk to a receiving card straight from the PC network port. This player does that same job: raw Ethernet frames, not a normal IP connection.

Cards are not all the same. Newer Z-series or other vendors can ignore this protocol. If Discover finds nothing, the card may need its original sender, or a different protocol.

The module wiring still has to be stored on the card once. Scan type, driver chip, and panel size are usually set with LEDVISION or LEDSetting the first time. After those settings are saved, this app can play content by itself.

## What you need

- A laptop with a **gigabit** Ethernet port. A 100 Mb/s port will not link reliably.
- A Cat5e or Cat6 cable from that port to the receiving card. Do not use Wi-Fi.
- The receiving card powered, with its HUB75 cables on the LED modules.
- Python 3.10 or newer.
- Permission to send raw Ethernet frames.

On Windows, install [Npcap](https://npcap.com) and enable WinPcap compatibility, then start the player as Administrator.

On Linux:

```bash
sudo setcap cap_net_raw,cap_net_admin+ep "$(readlink -f "$(which python3)")"
```

On macOS, run with `sudo`, or allow BPF devices:

```bash
sudo chmod o+rw /dev/bpf*
```

Video playback also needs `ffmpeg` on the PATH.

## Start the player

```bash
python3 -m pip install -r requirements.txt
python3 -m jjmplayer
```

The control window opens at `http://127.0.0.1:8765/`.

1. Choose the Ethernet port that is cabled to the card.
2. Press **Discover card**.
3. Set the panel width and height if the card reports the wrong size.
4. Send a red, green, or blue pattern. If the colors are swapped, change **Color order**.
5. Open an image or a video.

**Practice without a card** runs the same controls against a pretend 128×64 panel, so you can check the window before the hardware is connected.

Keep this traffic on the cable between the laptop and the card. The frames are broadcast-style Ethernet and will flood a normal home network if that port is shared.

## Tests

```bash
python3 -m unittest discover -s tests -v
```
