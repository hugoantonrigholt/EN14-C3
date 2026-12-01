# the camera server, runs on the pi. no page of its own: the web app's Scan page is the screen.
# every address answers json or a picture, on http://miko.local:8000
#   /stream            the live picture, for an <img> tag
#   /photo.jpg         one frame at stream size, instant
#   /still.jpg         one photo at the sensor's full size, about a second, for measuring and ML
#   /sharpness         how sharp the picture is right now
#   /sharpness/reset   POST, forget the sharpest picture so far (new sample or new spot)
#   /lock  /unlock     POST, freeze or free the exposure and white balance
#   /calibrate         POST, on an empty slide: makes the colour correction, then restarts to load it
#   /update            POST, new stream.py from the web app: checks it, swaps it in, restarts
#   /info              is the camera ok, what it's set to, which code runs

import hashlib
import io
import json
import os
import socket
import subprocess
import sys
import threading
import time
from datetime import datetime
from pathlib import Path

import numpy as np
from flask import Flask, Response, jsonify, request
from picamera2 import Picamera2
from picamera2.encoders import JpegEncoder, MJPEGEncoder
from picamera2.outputs import FileOutput

# full view, binned 2x2. drop to (820, 616) if the stream lags.
# not bigger: the sharpness halves it again, at 3280 that's finer than the lens and the bar jumps on noise
STREAM_SIZE = (1640, 1232)

STILL_SIZE = (3280, 2464)   # every pixel the v2 sensor has
PORT = 8000

# libcamera only knows the sensor (imx219), not that ours has no infrared filter.
# the noir file has the white balance and colours for that. a normal v2 camera = "imx219.json"
TUNING_FILE = "imx219_noir.json"

SHARP_ENOUGH = 0.95  # score above this counts as "sharp"
TREND_STEP = 0.05    # bar moved less than 5 % in a second = "steady"

TARGET_LEVEL = 220     # brightest bit of the empty background after locking, out of 255: bright, not clipped
MAX_EXPOSURE = 33000   # microseconds, one stream frame at 30 fps. darker than that = more gain instead
MAX_GAIN = 8.0

THIS_FILE = Path(__file__)
# the lock is saved here, so photos look the same after a restart too
LOCK_FILE = THIS_FILE.parent / "lock.json"
# made by /calibrate. the camera only reads a tuning file when it opens, so we restart after calibrating
MIKO_TUNING_FILE = THIS_FILE.parent / "miko_imx219_noir.json"


def version_of(code):
    # short fingerprint of the code. the web app makes the same one of its copy,
    # so the Scan page can tell if the pi runs older code. \r\n = windows line ends, those don't count
    return hashlib.md5(code.replace("\r\n", "\n").encode("utf-8")).hexdigest()[:8]


VERSION = version_of(THIS_FILE.read_text(encoding="utf-8-sig"))  # -sig skips the bom windows sometimes adds

# already running? almost always the miko-camera service, it starts by itself when the pi boots.
# then the port AND the camera are taken, so starting a second one can only fail. say why and stop
with socket.socket() as test:
    if test.connect_ex(("127.0.0.1", PORT)) == 0:  # 0 = something answered on 8000
        sys.exit(f"the camera server already runs on port {PORT} (the miko-camera service).\n"
                 "new code? press Update Pi on the Scan page, or:  sudo systemctl restart miko-camera\n"
                 "want to run it by hand instead?                 sudo systemctl stop miko-camera  then start this again")

# the camera opens in the background (keep_camera_open), so the server answers even when it can't.
# then /info says why, instead of the browser only seeing "connection refused"
camera = None
camera_error = "starting"  # None = the camera works, otherwise the reason it doesn't
stream_config = still_config = raw_config = None
TABLE_GAINS = None  # colour gains that go with our calibration, None = not calibrated

# flask runs every request in its own thread, the camera can only do one thing at a time
camera_lock = threading.Lock()

# filled in by the focus thread, read by the requests
focus = {"raw": 0.0, "best": 0.0, "worst": float("inf"), "score": 0.0, "trend": "steady", "hint": "starting",
         "passed_peak": False, "time": 0.0}
last_metadata = {}
locked_controls = {}  # empty = camera picks exposure and colour by itself


# ---------- camera ----------

class LiveFrames(io.BufferedIOBase):
    # the encoder writes every new jpeg in here. the stream and /photo.jpg just read the newest one,
    # so 3 people watching doesnt mean 3 times the work. same idea as picamera2's mjpeg_server example
    def __init__(self):
        self.frame = None
        self.new_frame = threading.Condition()

    def write(self, jpeg):
        with self.new_frame:
            self.frame = jpeg
            self.new_frame.notify_all()  # wake up everyone waiting for a frame


live = LiveFrames()


def use_lock(values):
    """Fix exposure and white balance to these values, in the stream and in the stills."""
    locked_controls.clear()
    locked_controls.update(
        AeEnable=False,
        AwbEnable=False,
        ExposureTime=int(values["ExposureTime"]),
        AnalogueGain=float(values["AnalogueGain"]),
        ColourGains=tuple(values["ColourGains"]),  # json turns the pair into a list, picamera wants a tuple
    )
    for config in (stream_config, still_config):
        config["controls"].update(locked_controls)


def start_stream():
    camera.configure(stream_config)
    try:
        # MJPEGEncoder = the pi 4's own jpeg chip, not the cpu. thats what makes it smooth
        camera.start_recording(MJPEGEncoder(), FileOutput(live))
    except Exception as error:
        # chip not there or busy: same stream made by the cpu, slower but it still works
        print("hardware jpeg failed, using the cpu instead:", error)
        camera.stop()  # safe also when it never started
        camera.configure(stream_config)
        camera.start_recording(JpegEncoder(), FileOutput(live))
    if locked_controls:
        camera.set_controls(locked_controls)  # restarting can drop the settings, put them back


def open_camera():
    global camera, stream_config, still_config, raw_config, TABLE_GAINS
    if MIKO_TUNING_FILE.exists():
        tuning = json.loads(MIKO_TUNING_FILE.read_text())
    else:
        tuning = Picamera2.load_tuning_file(TUNING_FILE)

    # calibrated = our tables are in there, we mark them with 5000 (the stock file never uses that number)
    shading = Picamera2.find_tuning_algo(tuning, "rpi.alsc")
    if shading["calibrations_Cr"][0]["ct"] == 5000:
        # the pi divides each table by its smallest number, so the overall colour has to come from the gains
        TABLE_GAINS = (min(shading["calibrations_Cr"][0]["table"]), min(shading["calibrations_Cb"][0]["table"]))
    else:
        TABLE_GAINS = None  # not calibrated, the lock uses auto white balance

    camera = Picamera2(tuning=tuning)
    stream_config = camera.create_video_configuration(main={"size": STREAM_SIZE})
    still_config = camera.create_still_configuration(main={"size": STILL_SIZE})
    # raw = straight from the sensor, before the pi touches the colours. SBGGR10 = 10 bit, 2 bytes a pixel
    raw_config = camera.create_still_configuration(raw={"format": "SBGGR10", "size": STILL_SIZE})
    # picamera2 cleans the stream faster and rougher than the stills by default.
    # same cleaning and sharpening for both, so the bar judges the picture the photo will have
    stream_config["controls"]["NoiseReductionMode"] = still_config["controls"]["NoiseReductionMode"]
    for config in (stream_config, still_config):
        config["controls"]["Sharpness"] = 1.0  # the default, written down so it can't change under us

    # a lock from last time? start with it, so today's photos match yesterday's
    locked_controls.clear()
    if LOCK_FILE.exists():
        use_lock(json.loads(LOCK_FILE.read_text()))
    start_stream()


def close_camera():
    global camera
    if camera is not None:
        try:
            camera.close()
        except Exception:
            pass  # half open or already gone, nothing left to close
        camera = None


def keep_camera_open():
    # runs forever next to the server: opens the camera, and again when it breaks
    global camera_error
    while True:
        if camera_error is not None:
            try:
                with camera_lock:
                    close_camera()
                    open_camera()
                focus["time"] = time.time()  # fresh start, dont count the time it was broken
                camera_error = None
                print("camera open")
            except Exception as error:
                camera_error = f"{type(error).__name__}: {error}"
                print("camera failed, trying again in 5 s:", camera_error)
                with camera_lock:
                    close_camera()
        time.sleep(5)


def restart_soon():
    # the service starts us again 3 s after we stop (Restart=on-failure in miko-camera.service).
    # wait 1 s first so the answer still reaches the browser
    def stop():
        with camera_lock:
            close_camera()
        os._exit(1)  # 1 = "failed", thats what makes the service restart us

    threading.Timer(1.0, stop).start()


app = Flask(__name__)


@app.before_request
def need_camera():
    # one check for every address that needs the camera, instead of one in each of them
    if camera_error is not None and request.path not in ("/info", "/update"):
        return jsonify(ok=False, error=camera_error), 503


@app.after_request
def allow_other_pages(response):
    # lets the web app (another address/port) fetch photos with javascript
    response.headers["Access-Control-Allow-Origin"] = "*"
    # without this javascript can't read our own X- headers on still.jpg
    response.headers["Access-Control-Expose-Headers"] = "*"
    return response


# ---------- sharpness ----------

def sharpness_of(grey):
    """How much the brightness jumps between neighbour pixels. sharp edges = big jumps = big number."""
    # average each 2x2 block into one pixel: 1640 wide -> 820, about 0.43 um per pixel at 40x.
    # full stream pixels (0.21 um) are finer than the lens can show, so the jumps there are
    # mostly noise. openflexure found the same: clean peak at 832x624, false peaks at full size
    h, w = grey.shape
    small = grey[: h // 2 * 2, : w // 2 * 2].astype(np.float32)
    small = small.reshape(h // 2, 2, w // 2, 2).mean(axis=(1, 3))
    # whole picture, not just the middle: a thin sample can have nothing in the middle
    # laplacian by hand: 4 x the pixel minus its 4 neighbours, 0 on a flat area
    edges = (4 * small[1:-1, 1:-1]
             - small[:-2, 1:-1] - small[2:, 1:-1]
             - small[1:-1, :-2] - small[1:-1, 2:])
    # a twice as bright picture has twice as big jumps (4x the variance), without being sharper.
    # dividing by brightness squared takes that out. x1000 only so the numbers are easy to read
    brightness = max(float(small.mean()), 1.0)
    return float(edges.var()) / brightness ** 2 * 1000


def hint_for(score, trend, passed_peak):
    # what the Scan page shows under the bar
    if score >= SHARP_ENOUGH and passed_peak:
        return "sharp, take the photo"
    if trend == "sharper":
        return "getting sharper, keep turning"
    if trend == "blurrier":
        return "getting blurrier, turn back"
    if not passed_peak:
        # 1.0 only means "best so far" until you've turned past the sharpest point once
        return "turn the focus wheel slowly to find the sharpest point"
    return "turn back slowly to the sharpest point"


def watch_focus():
    # runs forever next to the server, about 5 times a second
    global last_metadata, camera_error
    recent = []   # last 3 raw values, for the average
    history = []  # last 5 averages = about one second, for the trend
    while True:
        try:
            with camera_lock:
                request_ = camera.capture_request()
                frame = request_.make_array("main")
                last_metadata = request_.get_metadata()
                request_.release()
        except Exception as error:
            # camera not open yet, or gone. 10 s without a picture = broken, keep_camera_open opens it again
            if camera_error is None and time.time() - focus["time"] > 10:
                camera_error = f"no picture for 10 seconds: {error}"
            time.sleep(0.5)
            continue

        # green channel = most of the brightness, and the sensor has twice as many green pixels
        grey = frame[:, :, 1]
        recent = (recent + [sharpness_of(grey)])[-3:]  # average of 3, one noisy frame can't jump the bar
        raw = sum(recent) / len(recent)

        focus["best"] = max(focus["best"], raw)
        focus["worst"] = min(focus["worst"], raw)
        # noise gives every picture the same base number, also a blurry one. with few cells in view
        # that base is most of the number, and raw / best would stay above 0.9 all the time.
        # so the bar runs from the blurriest picture seen (0) to the sharpest (1)
        spread = focus["best"] - focus["worst"]
        seen_change = spread >= 0.02 * focus["best"]
        score = (raw - focus["worst"]) / spread if seen_change else 0.0  # 0 = nothing to compare yet
        if seen_change and score < 0.8:
            # fell well below the best, so the best really was a peak
            focus["passed_peak"] = True

        # compare with about a second ago, turning slowly changes too little per frame.
        # measured on the bar (part of the spread), not on raw: raw is mostly noise with few cells
        history = (history + [raw])[-5:]
        change = (raw - history[0]) / spread if seen_change else 0.0
        if len(history) < 5 or abs(change) < TREND_STEP:
            trend = "steady"
        else:
            trend = "sharper" if change > 0 else "blurrier"

        focus.update(raw=round(raw, 2), score=round(score, 3), trend=trend,
                     hint=hint_for(score, trend, focus["passed_peak"]), time=time.time())
        time.sleep(0.2)


# ---------- photos ----------

def newest_jpeg():
    # waits for the next frame from the encoder, so you never get the same one twice
    with live.new_frame:
        live.new_frame.wait(timeout=3)  # timeout so a full photo or a dead camera can't hang it forever
        return live.frame


def take_full_jpeg():
    buffer = io.BytesIO()
    with camera_lock:
        # the encoder has to stop for the big mode. one photo, then streaming again
        camera.stop_recording()
        camera.configure(still_config)
        camera.start()
        camera.capture_file(buffer, format="jpeg")
        camera.stop()
        start_stream()
    return buffer.getvalue()


def frames():
    while True:
        jpeg = newest_jpeg()
        if jpeg is None:
            continue  # camera hasn't made its first frame yet
        # multipart = the browser swaps in each new jpeg, which looks like video
        yield b"--frame\r\nContent-Type: image/jpeg\r\n\r\n" + jpeg + b"\r\n"


def camera_settings():
    return {
        "locked": bool(locked_controls),
        "exposure_us": last_metadata.get("ExposureTime"),
        "analogue_gain": last_metadata.get("AnalogueGain"),
        "colour_gains": last_metadata.get("ColourGains"),
    }


@app.route("/stream")
def stream():
    return Response(frames(), mimetype="multipart/x-mixed-replace; boundary=frame")


@app.route("/photo.jpg")
def photo():
    # a frame the encoder already made, so this is instant
    return Response(newest_jpeg(), mimetype="image/jpeg")


@app.route("/still.jpg")
def still():
    sharpness_now = focus["score"]  # read before, the still itself pauses the focus thread
    jpeg = take_full_jpeg()
    settings = camera_settings()
    # the photo's facts ride along as headers, so the back-end gets them in the same request
    headers = {
        "X-Sharpness": str(sharpness_now),
        "X-Locked": str(settings["locked"]).lower(),
        "X-Exposure-Us": str(settings["exposure_us"]),
        "X-Analogue-Gain": str(settings["analogue_gain"]),
        "X-Colour-Gains": str(settings["colour_gains"]),
        "X-Taken-At": datetime.now().isoformat(timespec="seconds"),
    }
    return Response(jpeg, mimetype="image/jpeg", headers=headers)


# ---------- focus and light ----------

@app.route("/sharpness")
def sharpness():
    return jsonify(score=focus["score"], best=round(focus["best"], 2), raw=focus["raw"],
                   trend=focus["trend"], passed_peak=focus["passed_peak"], hint=focus["hint"])


@app.route("/sharpness/reset", methods=["POST"])
def sharpness_reset():
    focus["best"] = 0.0
    focus["worst"] = float("inf")
    focus["passed_peak"] = False
    return jsonify(ok=True)


def frame_with(controls):
    """Set these controls and return a frame taken with them."""
    camera.set_controls(controls)
    for _ in range(4):
        # new settings take a few frames to reach the sensor, throw those away
        camera.capture_request().release()
    return camera.capture_array("main")


def expose_on_background():
    """Find the exposure that makes the empty background TARGET_LEVEL bright, with as little gain as possible."""
    # auto white balance on an empty slide = the lamp's own colour, so keep those colour gains.
    # after /calibrate the gains come from the tables instead, those are measured on the raw picture
    settled = camera.capture_metadata()
    colour_gains = TABLE_GAINS or settled["ColourGains"]
    exposure, gain = settled["ExposureTime"], 1.0
    for _ in range(10):
        frame = frame_with({"AeEnable": False, "AwbEnable": False, "ColourGains": colour_gains,
                            "ExposureTime": int(exposure), "AnalogueGain": gain})
        # 99.9 % instead of the very brightest pixel, so one hot pixel can't decide it
        level = float(np.percentile(frame[:, :, :3], 99.9))
        if abs(level - TARGET_LEVEL) < 0.05 * TARGET_LEVEL:
            break
        # screen brightness grows slower than exposure (gamma), so step by the square of the gap.
        # clamped, so a black or white frame can't make it jump wildly
        step = min(max((TARGET_LEVEL / max(level, 1.0)) ** 2, 0.25), 4.0)
        light = exposure * gain * step
        # longer exposure first (no noise), only past one frame time turn up the gain
        exposure = min(light, MAX_EXPOSURE)
        gain = min(max(light / MAX_EXPOSURE, 1.0), MAX_GAIN)
    return {"ExposureTime": int(exposure), "AnalogueGain": gain, "ColourGains": colour_gains}


@app.route("/lock", methods=["POST"])
def lock():
    # do it on an EMPTY bright part of the slide: then the light is set by the lamp, not by
    # how many cells happen to be in view, and every sample gets the same settings
    with camera_lock:
        values = expose_on_background()
        use_lock(values)
        camera.set_controls(locked_controls)
    LOCK_FILE.write_text(json.dumps(values))
    return jsonify(camera_settings())


@app.route("/unlock", methods=["POST"])
def unlock():
    # new lens or new light: let the camera find its settings again
    with camera_lock:
        locked_controls.clear()
        for config in (stream_config, still_config):
            for name in ("ExposureTime", "AnalogueGain", "ColourGains"):
                config["controls"].pop(name, None)
            config["controls"].update(AeEnable=True, AwbEnable=True)
        camera.set_controls({"AeEnable": True, "AwbEnable": True})
    LOCK_FILE.unlink(missing_ok=True)
    return jsonify(camera_settings())


# ---------- colour correction ----------
# without its lens the sensor makes the corners darker and a different colour, even with even light.
# fix: one photo of an empty slide, then a table per colour that boosts each part up to the middle.
# same steps as openflexure (bowman et al. 2020)

def white_photo():
    # raw = straight from the sensor, before the pi changes anything
    exposure = 1000
    for _ in range(10):
        camera.set_controls({"AeEnable": False, "AwbEnable": False, "AnalogueGain": 1.0, "ExposureTime": int(exposure)})
        for _ in range(4):
            camera.capture_request().release()  # new settings take a few frames, throw those away
        # 2 bytes per pixel so view as uint16. rows can have padding at the end, cut that off
        raw = camera.capture_array("raw").view(np.uint16)[:, :STILL_SIZE[0]]
        raw = raw.astype(np.float32) - 64  # 64 = black, the sensor never goes lower
        # brightest bit at 400 of the ~960 left: bright but far from clipping. openflexure uses 400 too
        level = max(float(np.percentile(raw, 99.9)), 1.0)
        if abs(level - 400) < 20:
            break
        exposure = exposure * min(400 / level, 8.0)  # raw has no gamma, double exposure = double level
    return raw


def blocks_of(colour):
    # 12 x 16 blocks with the mean of each, the pi 4 tables are always that size
    h = colour.shape[0] // 12
    w = colour.shape[1] // 16
    # same reshape trick as in sharpness_of, the last few pixels that don't fit are dropped
    return colour[: h * 12, : w * 16].reshape(12, h, 16, w).mean(axis=(1, 3))


def rounded(table):
    return [round(float(x), 3) for x in table.flatten()]


@app.route("/calibrate", methods=["POST"])
def calibrate():
    # do it on an EMPTY bright part of the slide, same as the lock
    with camera_lock:
        camera.stop_recording()  # same as the full photo: the encoder can't stay on for the raw mode
        camera.configure(raw_config)
        camera.start()
        raw = white_photo()
        camera.stop()
        start_stream()

    # the sensor is a grid of 2x2: blue green / green red. every second pixel = one colour
    blue = blocks_of(raw[0::2, 0::2])
    green = (blocks_of(raw[0::2, 1::2]) + blocks_of(raw[1::2, 0::2])) / 2
    red = blocks_of(raw[1::2, 1::2])

    # start from the stock noir file every time, not from an old calibration
    new = Picamera2.load_tuning_file(TUNING_FILE)
    shading = Picamera2.find_tuning_algo(new, "rpi.alsc")
    shading["luminance_lut"] = rounded(green.max() / green)  # dark corners boosted up to the brightest bit
    shading["calibrations_Cr"] = [{"ct": 5000, "table": rounded(green / red)}]  # red as strong as green everywhere
    shading["calibrations_Cb"] = [{"ct": 5000, "table": rounded(green / blue)}]
    shading["luminance_strength"] = 1.0  # stock only uses 70 % of the brightness fix
    shading["n_iter"] = 0  # dont let the camera change our tables by itself
    Picamera2.find_tuning_algo(new, "rpi.geq")["offset"] = 65535  # always even out the 2 greens
    Picamera2.find_tuning_algo(new, "rpi.contrast")["ce_enable"] = 0  # no contrast boost that depends on whats in view
    MIKO_TUNING_FILE.write_text(json.dumps(new, indent=2))

    # the old lock was made without the correction, so its wrong now
    LOCK_FILE.unlink(missing_ok=True)
    restart_soon()  # the camera only reads the new tuning file when it opens
    return jsonify(ok=True, message="Miko restarts to load the colour correction, back in about 5 seconds. "
                                    "Then lock the light again.")


# ---------- the pi itself ----------

def pi_temperature():
    try:
        with open("/sys/class/thermal/thermal_zone0/temp") as f:
            return int(f.read()) / 1000  # file is in thousandths of a degree
    except OSError:
        return None


def pi_throttled():
    # vcgencmd says throttled=0x0 when power and heat are fine, anything else = the pi slowed down
    try:
        answer = subprocess.run(["vcgencmd", "get_throttled"], capture_output=True, text=True, timeout=2)
        return answer.stdout.strip().split("=")[1] != "0x0"
    except (OSError, IndexError, subprocess.TimeoutExpired):
        return None


@app.route("/update", methods=["POST"])
def update():
    # the web app sends its own copy of this file. check it, swap it in, restart with it
    code = request.get_data(as_text=True).replace("\r\n", "\n")
    try:
        compile(code, "stream.py", "exec")  # only reads it, doesnt run it. catches typos, not every bug
    except SyntaxError as error:
        return jsonify(ok=False, error=f"line {error.lineno}: {error.msg}"), 400

    # keep the old one: if the new code crashes on start, ssh in and copy stream.py.old back
    THIS_FILE.with_suffix(".py.old").write_text(THIS_FILE.read_text(encoding="utf-8-sig"), encoding="utf-8")
    new_file = THIS_FILE.with_suffix(".py.new")
    new_file.write_text(code, encoding="utf-8")
    new_file.replace(THIS_FILE)  # replace = all at once, the service never sees half a file
    restart_soon()
    return jsonify(ok=True, version=version_of(code),
                   message="Miko restarts with the new code, back in about 5 seconds.")


@app.route("/info")
def info():
    # ok = camera open and the focus thread got a frame in the last 3 seconds, so it really works
    camera_ok = camera_error is None and time.time() - focus["time"] < 3
    calibrated_at = None
    if MIKO_TUNING_FILE.exists():
        calibrated_at = datetime.fromtimestamp(MIKO_TUNING_FILE.stat().st_mtime).isoformat(timespec="minutes")
    return jsonify(
        ok=camera_ok,
        camera_error=camera_error,
        version=VERSION,
        camera=camera.camera_properties.get("Model") if camera else None,
        stream_size=list(STREAM_SIZE),
        still_size=list(STILL_SIZE),
        temperature_c=pi_temperature(),
        throttled=pi_throttled(),
        calibrated=TABLE_GAINS is not None,
        calibrated_at=calibrated_at,
        time=datetime.now().isoformat(timespec="seconds"),
        **camera_settings(),
    )


if __name__ == "__main__":
    # daemon = stops together with the server
    threading.Thread(target=keep_camera_open, daemon=True).start()
    threading.Thread(target=watch_focus, daemon=True).start()
    # 0.0.0.0 so other computers can reach it, not only the pi itself
    app.run(host="0.0.0.0", port=PORT, threaded=True)
