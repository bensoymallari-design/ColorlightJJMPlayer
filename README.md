# ColorlightJJMPlayer

.NET desktop player for Colorlight receiving cards. It sends pictures from this computer over Ethernet, without Colorlight’s media player and without a sending card.

The published Windows app is self-contained. The laptop does not need Python or a separate .NET install.

## Is this possible?

Yes, for receiving cards that accept the direct PC Ethernet protocol. Colorlight 5A-75B cards are the best documented match, and 5A-75E cards use the same kind of gigabit Ethernet link. A receiving card and a sending card are different devices:

- A **sending card** takes HDMI, DVI, or USB from a computer and drives a wall of receiving cards.
- A **receiving card** sits behind the LED modules and lights the panels.

LEDSetting and LEDUpgrade still configure and update the card. Player Master talks to a Colorlight player. This app is the laptop-to-receiving-card player for cards that accept raw Ethernet from a PC.

Cards are not all the same. If Discover finds nothing, the card may need its original sender or player, or a different protocol.

The module wiring still has to be stored on the card once with LEDSetting. Scan type, driver chip, and panel size are saved there. After that, this app can play content by itself.

## What you need

- A Windows laptop with a **gigabit** Ethernet port. A 100 Mb/s port will not link reliably.
- A Cat5e or Cat6 cable from that port to the receiving card. Do not use Wi-Fi.
- The receiving card powered, with its HUB75 cables on the LED modules.
- [Npcap](https://npcap.com), with WinPcap compatibility enabled. Windows does not let an ordinary program send these Ethernet frames without that driver.
- Start the app as Administrator.

Video playback also needs `ffmpeg` on the PATH. Images and test patterns do not.

## Run the Windows app

If you have the published folder, open `ColorlightJJMPlayer.exe`.

To build it yourself on a computer with the .NET 10 SDK:

```bash
dotnet publish src/ColorlightJJMPlayer/ColorlightJJMPlayer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

1. Choose the real Ethernet port that is cabled to the card. Do not choose an entry whose name contains QoS, WFP, Filter, or Local Area Connection*.
2. Press **Discover card**. The receiving card’s Ethernet light should be green. If it is off, the card has no link and the panel cannot show a picture.
3. Set the panel width and height if the card reports the wrong size.
4. Send a red, green, or blue pattern. If the colors are swapped, change **Color order**.
5. Open an image or a video.

**Practice without a card** runs the same controls against a pretend 128×64 panel.

Keep this traffic on the cable between the laptop and the card. The frames are broadcast-style Ethernet and will flood a normal home network if that port is shared.

## Tests

```bash
dotnet test ColorlightJJMPlayer.slnx
```
