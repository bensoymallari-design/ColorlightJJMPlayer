# ColorlightJJMPlayer

.NET desktop player for Colorlight receiving cards. It sends pictures from this computer over Ethernet, without Colorlight’s media player and without a sending card.

The published Windows app is self-contained. The laptop does not need Python or a separate .NET install.

## Is this possible?

Yes, for receiving cards that accept the direct PC Ethernet protocol. Colorlight 5A-75B and 5A-75E cards use that same gigabit Ethernet format. A card that already shows a picture through a controller still needs this laptop link before this app can replace the controller. A receiving card and a sending card are different devices:

- A **sending card** takes HDMI, DVI, or USB from a computer and drives a wall of receiving cards.
- A **receiving card** sits behind the LED modules and lights the panels.

LEDSetting and LEDUpgrade still configure and update the card. Player Master talks to a Colorlight player. This app is the laptop-to-receiving-card player for cards that accept raw Ethernet from a PC.

Cards are not all the same. If Discover finds nothing, the card may need its original sender or player, or a different protocol.

The module wiring still has to be stored on the card once. On a Colorlight card that file is the receiving-card parameter file, usually `.rcvbp`, saved with LEDSetting. An `.rcg` file is a different brand’s format and does not configure a 5A-75E. A vertical layout belongs in that saved file. If the same card shows a steady picture from the controller, the file is already doing that mapping, and this player only has to send the size the card reports. Firmware from LEDUpgrade is needed only when the firmware already on the card cannot drive the modules. After the card is configured, this app can play content by itself.

## What you need

- A **gigabit** Ethernet port, either built into the laptop or on a USB gigabit adapter. A 100 Mb/s adapter is not enough for the 5A-75E.
- A Cat5e or Cat6 cable from that same adapter to either Ethernet socket on the first receiving card. Chain any further cards from card to card. Do not use Wi-Fi, and do not put a normal switch between the laptop and the cards.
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

1. Choose the adapter that is cabled to the card. If the cable is in a USB adapter, choose that USB adapter. The entry should say **up** and **1000 Mb/s**. Do not choose an entry whose name contains QoS, WFP, Filter, or Local Area Connection*.
2. Press **Discover card**. On a 5A-75E, the green signal light flashes about once a second when the Ethernet link is up. A steady red light only means the card has power. The player fills in the width and height reported by the card. Send that full size. A smaller size lights only part of the panel.
3. For a wall of several cards, set **Cards across** and the **Connection**. Each card is a box, and the yellow line follows the cable from card 0. **Horizontal snake** goes left to right, then right to left on the next row. **Vertical snake** goes down one column, then up the next. Press **Apply card positions**. The player tells each card where it sits and sets the width and height to the whole wall. Then open the video. Fill and crop, or fit, uses that full wall. X and Y still move one card if the cable order is not one of those patterns.
4. Change the width and height only if the card reports the wrong size. A vertical cabinet file is stored on the card. Send the width and height the card reports. This player does not rotate the picture.
5. Send a red, green, or blue pattern. If the colors are swapped, change **Color order**. On a wall, send **Grid** after applying positions and check that the lines continue from one card to the next.
6. The line under the preview shows the measured send rate and how many milliseconds one frame took to send. A 192×512 frame should leave in a few milliseconds. A larger wall takes longer. **Packet repeat** is how the player sends each picture. Firmware 13 and newer, including this card's firmware 17.72, needs **Sync and brightness**: the brightness packet and the sync packet go out twice, and each pixel row goes out once. Discover selects that from the firmware the card reports. **Off** sends every packet once, for firmware 12 and older. **All packets** also sends every pixel row twice. Use that only if a card shows a partial picture with the rows sent once.
7. Open an image or a video. Video plays at normal speed. **Refresh** is how often the panel is updated: 10, 20, 30, 40, or 60. It does not follow the file by itself. Set **60** for a 60 fps video if you want those frames kept. A larger file, including 4K, is scaled so its longest side is at most 1920, then fitted to the wall. Changing Refresh while a video is open starts that video again at the new rate. **Fill and crop** is the default, so the picture covers the panel. **Fit inside the panel** keeps the whole picture and leaves black bars. Changing Fit, width, or height refits the image or video that is already open.
8. Drag the preview’s side edges to give the panel preview more room. On the preview, drag the picture to move it and drag a handle to resize it. Hold Shift to keep the picture’s shape. Edges and the panel center snap into place, and guide lines show that alignment. The picture position and size boxes do the same placement in panel pixels. After card positions are applied, the preview outlines each card and draws the same yellow connection line.

**Practice without a card** runs the same controls against a pretend 128×64 panel. **Practice wall of 4 cards** draws four boxes and a horizontal snake so the connection line can be checked without hardware.

Keep this traffic on the cable between the laptop and the card. The frames are broadcast-style Ethernet and will flood a normal home network if that port is shared.

## Tests

```bash
dotnet test ColorlightJJMPlayer.slnx
```
