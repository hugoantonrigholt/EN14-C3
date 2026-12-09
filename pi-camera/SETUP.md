# Setting up the Raspberry Pi for Miko's camera

From a blank SD card to a live picture on the Scan page. There is no terminal in any of it: you flash the card, start the Pi, and press **Set up Miko** on the Scan page.

## What you need

- Raspberry Pi 4 with the official 5 V 3 A USB-C power supply, and a micro SD card (16 GB is enough)
- Pi Camera V2 with its ribbon cable, already in Miko
- A laptop that can write the SD card (a slot or a USB card reader), with the project running (`dotnet watch`, see [GETTING-STARTED.md](../GETTING-STARTED.md))
- A phone with a hotspot, for the first set-up

## 1. Get the hotspot ready

The first set-up goes over a phone's hotspot. School Wi-Fi (eduroam) needs a login a Pi can't do.

- **The hotspot's name must not contain an apostrophe.** An iPhone names its hotspot after the phone ("Hugo's iPhone") with a curly `’` that Imager can't match. Rename the phone under **Settings > General > About > Name**, for example to `HugoPhone`.
- On an iPhone, turn on **Maximise Compatibility** under Personal Hotspot, and keep that screen open while the Pi starts: an iPhone hides its hotspot when nothing is connected.

## 2. Flash the SD card

1. If the card sits in an adapter, push the small slider on its side **up** (towards the contacts). Down = read only.
2. Install **Raspberry Pi Imager** from raspberrypi.com/software and open it.
3. Device: **Raspberry Pi 4**. Operating system: **Raspberry Pi OS (64-bit)**. Storage: the SD card.
4. Choose to customise the settings and fill in **every page**:
   - Hostname: `miko`
   - **User: a username and password.** Write them down, the Set up Miko button asks for them. Don't skip this page
   - Wi-Fi: the hotspot's name exactly as the phone shows it, its password, country `NL`
   - Remote access: **SSH on**, with password login
5. Write the card. If Windows asks to format a disk, click **Cancel**: that is the Linux part of the card.

## 3. Start the Pi

1. Power off, check the camera ribbon sits firmly at both ends.
2. Turn on the hotspot, put the card in the Pi and plug in the power. The first start takes 3 to 5 minutes.
3. Connect the **laptop to the same hotspot**, not to eduroam.

## 4. Press Set up Miko

On the Scan page, open **Set up Miko** in the Microscope card, type the username and password from step 2, and press the button. In about 10 seconds the page says "Miko is set up", and the live picture appears.

What the button does: it logs into the Pi over the network, copies `stream.py`, `openflexure_imx219.json`, `miko-camera.service` and `setup.sh` from `pi-camera/pi`, and runs `setup.sh` there. That script puts the camera code in `/opt/miko-camera`, makes it start at every boot, and lets the Pi hand out an address on its Ethernet port. The password is only used for that one login and isn't saved.

## Using it from then on

Plug in Miko's power, wait a minute, open the Scan page. Two ways to connect, both without any setting on the laptop:

- **The same hotspot** as the laptop, or
- **the Ethernet cable** from the laptop to the Pi. The Pi gives the laptop an address on the cable; the laptop keeps its internet on Wi-Fi. On the cable Miko is `10.42.0.1`, with `169.254.42.1` as a backup for a laptop that didn't get an address. The Scan page tries both by itself.

**Not connecting?** Open **Connection log** under Microscope on the Scan page. It lists the laptop's network adapters and their addresses, what `miko.local` points to, and what happened at each address Miko can have (name not found, no answer, refused, or working), with the most likely fix on the last line. When Miko answers over the hotspot, the log also shows how Miko sees its cable: plugged in or not, whether it hands out addresses, and which laptops got one.

**New camera code?** Change `pi-camera/pi/stream.py` in the project and press **Set up Miko** again, over the hotspot or the cable.

## Turning it off

Pull the power only when the green light on the Pi isn't blinking. **Never while it blinks**: the Pi is writing to the card then, and a cut can damage it so the Pi no longer starts. Then the fix is flashing the card again (steps 2 to 4).

## When something goes wrong

| What the Scan page says | Cause | Fix |
|---|---|---|
| "No microscope connected (…: it refused or wasn't found)" | The Pi is still starting, isn't on the same hotspot or cable, or was never set up | Wait 5 minutes after power-on. Check the laptop is on the hotspot. Then press Set up Miko |
| "Couldn't reach Miko at miko.local" (after Set up Miko) | The Pi isn't on the network yet | Wait until the Pi shows on the phone's hotspot screen. Never shows up: the Wi-Fi name or password on the card is wrong (often the apostrophe), flash again |
| "Wrong username or password for Miko" | Not the ones typed in Imager | Type them again. Forgotten: flash again with new ones |
| "Set up stopped on the Pi: …" | `setup.sh` failed, the text after it says where | Send that text to Hugo |
| "Miko's camera is set up, but the cable isn't: …" | `setup.sh` couldn't get the cable working; the text says which step | The hotspot works. "couldn't install": the Pi had no internet, press Set up Miko again over the hotspot. Anything else: send the text to Hugo |
| Log: "Cable: plugged in, but Miko didn't hand out an address" | The cable went in before the Pi had started, Windows gave up asking | Unplug the cable from the laptop and plug it back in once Miko has been on for a minute |
| Log: "Miko's cable: … profile miko-cable MISSING" or "older and can't tell" | This Pi was set up before the cable fix | Press Set up Miko once over the hotspot |
| Log: "miko.local: looking up the name took over 6 seconds" | Windows' `.local` lookups are slow and flaky | Nothing: once Miko is found, the page uses its IP address instead of the name |
| Camera: "RuntimeError…" or "no picture for 10 seconds" | The camera doesn't open, almost always the ribbon | Power off, reseat both ends of the ribbon. The server tries again every 5 seconds by itself |
| Picture is pink or purple | It is the **NoIR** camera, which has no infrared filter | Normal. Under Miko's own LED it looks right |
| Stream lags | Big frames over Wi-Fi | Use the cable, or set `STREAM_SIZE = (820, 616)` in `stream.py` and press Set up Miko |
| Lock light takes long, picture still dark | Not enough light, so it turns up the gain | Turn up the LED, then lock again |
| Bar jumps around without touching anything | Dim picture, the noise looks like edges | More light, then **Lock light** |
| Red light on the Pi, green never blinks | The Pi doesn't start, most often a card damaged by pulling the power | Official power supply, flash the card again |
