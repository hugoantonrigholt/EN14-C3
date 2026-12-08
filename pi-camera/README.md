# Miko camera

The Raspberry Pi inside Miko runs a small web server that gives out the camera's picture. The web app gets the live view and the photos from this server over the network, so nobody needs to touch the Pi to use the camera. The server has no page of its own: it answers with pictures and JSON, and the web app's **Scan** page is the screen for it. It only uses what Raspberry Pi OS already has (Picamera2, numpy and Python's own `http.server`), so nothing is installed on the Pi.

To set up a Pi from scratch, follow [SETUP.md](SETUP.md): flash the card, start the Pi, press **Set up Miko** on the Scan page.

## What is in this folder

| File | What it does |
|---|---|
| `pi/stream.py` | The camera server: live picture and photos on port 8000 |
| `pi/miko-camera.service` | Starts the server at boot, and again after Calibrate colour restarts it |
| `pi/setup.sh` | What the Set up Miko button runs on the Pi: puts the code in `/opt/miko-camera`, turns on the service, sets up the Ethernet port |
| `pi/openflexure_imx219.json` | OpenFlexure's camera tuning file for this sensor without its lens, unchanged (GPL-3.0, from [their server](https://gitlab.com/openflexure/openflexure-microscope-server/-/tree/d72855e5410cd10756b30b1fd1f2ca7ac36dda26/src/openflexure_microscope_server/things/camera/tuning_files/vc4)). Until Miko is calibrated, `stream.py` borrows its colour tables for the edges |

The Set up Miko button itself is `Services/PiSetup.cs` in the web app.

## The addresses

The laptop has to be on the same hotspot as the Pi, or on the Ethernet cable to it. The name is `http://miko.local:8000`; on the cable the Pi is also `10.42.0.1` and `169.254.42.1`. The web app tries all three (`Services/PiLocator.cs`) and then uses the IP address that answered, because Windows' `.local` lookups are slow and flaky.

| Address | What you get |
|---|---|
| `/stream` | The live picture, 832 x 624 so it keeps up over Wi-Fi. For an `<img>` tag |
| `/still.jpg` | One photo, 3280 x 2464, takes about a second. The sharpness just before the photo comes along in the `X-Sharpness` header (0 to 1) |
| `/sharpness` | How sharp the picture is now: `{"score": 0.97, "passed_peak": true, "hint": "sharp, take the photo"}` |
| `POST /sharpness/reset` | Forgets the sharpest picture so far: a new sample, or a new spot on the slide |
| `POST /lock` | Keeps the white balance, sets the exposure so the brightest part of the background is 220 of 255 with the lowest gain, and saves it on the Pi. On an empty part of the slide, before focusing |
| `POST /unlock` | Lets the camera choose again and forgets the saved lock |
| `POST /calibrate` | Takes a raw photo of the empty slide, writes the colour correction next to `stream.py`, forgets the lock and restarts the server to load it (back in about 5 seconds) |
| `POST /uncalibrate` | Throws that colour correction away again and restarts |
| `/info` | `ok`, `camera_error`, `calibrated`, `calibrated_at`, `locked`, exposure and gains |
| `/network` | The cable as the Pi sees it: plugged in, its addresses, whether `miko-cable` is on and hands out addresses, which laptops got one. Works without the camera too. For the connection log on the Scan page |
| `POST /set` | TEMP, for the test board on the Scan page: sets camera values by hand |

The server starts even when the camera can't open, and tries the camera again every 5 seconds. Until it works, every address except `/info` and `/network` answers `503` with the reason. So "connection refused" always means the server itself isn't running, never that the camera is broken.

## The sharpness

The server works out the sharpness about 5 times a second from the 1640 x 1232 picture, with each 2 x 2 block averaged into one pixel (about 0.43 µm per pixel at 40x): the bigger the jumps in brightness between neighbouring pixels, the sharper. Finer pixels than that mostly show noise; OpenFlexure found the same and measures at 832 x 624 (Knapper et al., 2021). Brighter pictures have bigger jumps without being sharper, so the number is divided by the brightness squared.

That number depends on the sample, so the `score` runs from the blurriest picture since the last reset (0) to the sharpest (1): **1.0 means as sharp as it has been**. A score is only called sharp once the student has turned past the sharpest point (`passed_peak`), because before that every new best scores 1.0.

## Known limits

- Taking a photo or calibrating stops the live view for 1 to 2 seconds: the encoder can't run in the full-size mode. The page picks it up again by itself.
- The lock is for everyone using the server, not per user. It is saved on the Pi, so photos from different days match. Lock on an empty bright part of the slide; unlock when the lens or the light changes.
- The bar can't tell dust from cells. Dust on the other side of the glass gives a second sharp point. Landed on specks? Click New sample and keep turning.
- `miko.local` only works on the same hotspot as the Pi or on the cable, not on eduroam.
- The camera is the NoIR version, so colours look pink in daylight; under Miko's LED they look normal. With a normal Camera V2, set `TUNING_FILE = "imx219.json"` in `pi/stream.py`.
- Without its lens the sensor makes the corners darker and another colour than the middle. Calibrate colour fixes that for this microscope. Pressing Set up Miko again keeps the calibration.
- No password protects the camera server. Anyone on the same network can see the camera. Fine on the cable or a phone hotspot, not on a shared network.
