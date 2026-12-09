# the camera server, runs on the pi. no page of its own: the web app's Scan page is the screen.
# only uses what raspberry pi os already has (picamera2, numpy and python's own web server),
# so nothing needs installing. the web app's "Set up Miko" button copies this file to the pi.
# every address answers json or a picture, on http://miko.local:8000
#   /stream            the live picture, for an <img> tag
#   /still.jpg         one photo at the sensor's full size, about a second, for measuring and ML
#   /sharpness         how sharp the picture is right now
#   /sharpness/reset   POST, forget the sharpest picture so far (new sample or new spot)
#   /lock  /unlock     POST, freeze or free the exposure and white balance
#   /calibrate         POST, on an empty slide: makes the colour correction, then restarts to load it
#   /uncalibrate       POST, throws our colour correction away again, then restarts
#   /set               POST, TEMP for the test board: set camera values by hand, body is json
#   /info              is the camera ok and what it's set to

import io
import json
import os
import socket
import subprocess
import threading
import time
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import numpy as np
from picamera2 import Picamera2
from picamera2.encoders import JpegEncoder, MJPEGEncoder
from picamera2.outputs import FileOutput

# full view, binned 2x2. the focus bar measures on this one.
# not bigger: the sharpness halves it again, at 3280 that's finer than the lens and the bar jumps on noise
STREAM_SIZE = (1640, 1232)
# what the browser gets for the live view: a second, small copy of the same picture.
# 4x less data than 1640, so the hotspot keeps up and the picture doesn't run behind.
# both numbers divide by 16: the jpeg chip works in blocks of 16, with 820 x 616 it filled up
# the last block with a green line at the bottom
LIVE_SIZE = (832, 624)
# how much data the live view may use per second. at 4 million the picture got blotchy
# (the chip throws detail away to stay under it), 10 million keeps the cells clean
LIVE_BITRATE = 10_000_000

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

FOLDER = Path(__file__).parent
# the lock is saved here, so photos look the same after a restart too
LOCK_FILE = FOLDER / "lock.json"
# made by /calibrate. the camera only reads a tuning file when it opens, so we restart after calibrating
MIKO_TUNING_FILE = FOLDER / "miko_imx219_noir.json"
# openflexure's tuning file for this sensor without its lens (gpl-3.0, unchanged, see the README).
# until miko has its own calibration we borrow its colour tables
OPENFLEXURE_FILE = FOLDER / "openflexure_imx219.json"

# the camera opens in the background (keep_camera_open), so the server answers even when it can't.
# then /info says why, instead of the browser only seeing "connection refused"
camera = None
camera_error = "starting"  # None = the camera works, otherwise the reason it doesn't
stream_config = still_config = raw_config = None
TABLE_GAINS = None  # colour gains that go with our calibration, None = not calibrated

# every request runs in its own thread, the camera can only do one thing at a time
camera_lock = threading.Lock()

# filled in by the focus thread, read by the requests
focus = {"raw": 0.0, "best": 0.0, "worst": float("inf"), "score": 0.0, "trend": "steady", "hint": "starting",
         "passed_peak": False, "time": 0.0}
last_metadata = {}
locked_controls = {}  # empty = camera picks exposure and colour by itself


# ---------- camera ----------

class LiveFrames(io.BufferedIOBase):
    # the encoder writes every new jpeg in here. every viewer of the stream just reads the newest one,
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
        camera.start_recording(MJPEGEncoder(bitrate=LIVE_BITRATE), FileOutput(live))
    except Exception as error:
        # chip not there or busy: same stream made by the cpu, slower but it still works
        print("hardware jpeg failed, using the cpu instead:", error)
        camera.stop()  # safe also when it never started
        camera.configure(stream_config)
        camera.start_recording(JpegEncoder(), FileOutput(live))
    if locked_controls:
        camera.set_controls(locked_controls)  # restarting can drop the settings, put them back


def fixed_settings(tuning):
    # two things the camera would otherwise decide per picture. fixed, so every photo gets the same treatment
    Picamera2.find_tuning_algo(tuning, "rpi.geq")["offset"] = 65535  # always even out the 2 greens
    Picamera2.find_tuning_algo(tuning, "rpi.contrast")["ce_enable"] = 0  # no contrast boost that depends on whats in view


def default_tuning():
    """The tuning for a miko that isn't calibrated yet: the stock noir file with openflexure's colour tables."""
    tuning = Picamera2.load_tuning_file(TUNING_FILE)
    fixed_settings(tuning)
    if OPENFLEXURE_FILE.exists():
        theirs = Picamera2.find_tuning_algo(json.loads(OPENFLEXURE_FILE.read_text()), "rpi.alsc")
        shading = Picamera2.find_tuning_algo(tuning, "rpi.alsc")
        # the stock tables are made for the camera's own lens, which miko doesn't have. openflexure measured
        # theirs on the same sensor without lens, so the colour at the edges is already close
        shading["calibrations_Cr"] = theirs["calibrations_Cr"]
        shading["calibrations_Cb"] = theirs["calibrations_Cb"]
        # how dark the corners are depends on our own lamp and lenses, so no brightness fix until we calibrate
        shading["luminance_lut"] = [1.0] * 192
        shading["luminance_strength"] = 1.0
        shading["n_iter"] = 0  # dont let the camera change the tables by itself
    return tuning


def open_camera():
    global camera, stream_config, still_config, raw_config, TABLE_GAINS
    tuning = default_tuning()
    if MIKO_TUNING_FILE.exists():
        try:
            tuning = json.loads(MIKO_TUNING_FILE.read_text())
        except ValueError:
            print("miko_imx219_noir.json is broken, using the default colours. calibrate again")

    # calibrated = our tables are in there, we mark them with 5000 (the stock file never uses that number)
    shading = Picamera2.find_tuning_algo(tuning, "rpi.alsc")
    if shading["calibrations_Cr"][0]["ct"] == 5000:
        # the pi divides each table by its smallest number, so the overall colour has to come from the gains
        TABLE_GAINS = (min(shading["calibrations_Cr"][0]["table"]), min(shading["calibrations_Cb"][0]["table"]))
    else:
        TABLE_GAINS = None  # not calibrated, the lock uses auto white balance

    camera = Picamera2(tuning=tuning)
    camera.options["quality"] = 95  # jpeg quality of the full photo, picamera2's own default is 90
    # lores = the small copy, encode="lores" = the jpeg encoder works on that one (picamera2's standard way)
    # queue=False = never hand out a frame that was waiting, the focus bar always measures the newest one
    stream_config = camera.create_video_configuration(main={"size": STREAM_SIZE}, lores={"size": LIVE_SIZE},
                                                      encode="lores", queue=False)
    # one frame every 33333 us = 30 a second, also in a dim picture (then it adds gain instead of
    # a longer exposure). already the default for video, written down so it can't change under us
    stream_config["controls"]["FrameDurationLimits"] = (33333, 33333)
    still_config = camera.create_still_configuration(main={"size": STILL_SIZE})
    # raw = straight from the sensor, before the pi touches the colours. SBGGR10 = 10 bit, 2 bytes a pixel
    raw_config = camera.create_still_configuration(raw={"format": "SBGGR10", "size": STILL_SIZE})
    # the stream keeps picamera2's fast noise cleaning (the photo-quality one costs time on every frame)
    for config in (stream_config, still_config):
        # all four are the defaults, written down so they can't change under us (openflexure pins the same)
        config["controls"].update(Sharpness=1.0, Brightness=0.0, Contrast=1.0, Saturation=1.0)

    # a lock from last time? start with it, so today's photos match yesterday's
    locked_controls.clear()
    if LOCK_FILE.exists():
        use_lock(json.loads(LOCK_FILE.read_text()))
    start_stream()


def close_camera():
    global camera
    if camera is not None:
        try:
            camera.stop_recording()  # also stops the encoder, otherwise every reopen leaves one running
        except Exception:
            pass
        try:
            camera.close()
        except Exception:
            pass  # half open or already gone, nothing left to close
        camera = None


def keep_camera_open():
    # runs forever next to the server
    # opens the camera, and again when it breaks
    global camera_error
    failures = 0
    while True:
        if camera_error is not None:
            try:
                with camera_lock:
                    close_camera()
                    open_camera()
                focus["time"] = time.time()  # fresh start, dont count the time it was broken
                camera_error = None
                failures = 0
                print("camera open")
            except Exception as error:
                failures += 1
                camera_error = f"{type(error).__name__}: {error} (check the camera cable)"
                print("camera failed, trying again in 5 s:", camera_error)
                with camera_lock:
                    close_camera()
                if failures >= 12:
                    # a minute of failing: every try leaves a bit of picamera2 behind, so start completely fresh.
                    # exit 1 = the service starts us again in 3 s
                    os._exit(1)
        time.sleep(5)


def restart_soon():
    # the service starts us again 3 s after we stop (Restart=on-failure in miko-camera.service).
    # wait 1 s first so the answer still reaches the browser
    def stop():
        with camera_lock:
            close_camera()
        os._exit(1)  # 1 = "failed", thats what makes the service restart us

    threading.Timer(1.0, stop).start()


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
                request = camera.capture_request(wait=2)  # wait=2: no frame in 2 s = an error, not stuck forever
                frame = request.make_array("main")
                last_metadata = request.get_metadata()
                request.release()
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


def in_mode(config, work):
    """Stop the live view, do work() with the camera in another mode, start the live view again."""
    with camera_lock:
        camera.stop_recording()  # the jpeg encoder can't stay on in the photo and raw modes
        try:
            camera.configure(config)
            camera.start()
            return work()
        finally:
            # also when work() fails, otherwise the live view stays off
            camera.stop()
            start_stream()


def take_full_jpeg():
    buffer = io.BytesIO()

    def photo():
        # the first frames after the switch can still have the old settings. wait a bit and
        # throw one away, then the photo is taken with the locked light for sure
        time.sleep(0.2)
        camera.capture_request(wait=5).release()
        camera.capture_file(buffer, format="jpeg", wait=5)

    in_mode(still_config, photo)
    return buffer.getvalue()


def camera_settings():
    return {
        "locked": bool(locked_controls),
        "exposure_us": last_metadata.get("ExposureTime"),
        "analogue_gain": last_metadata.get("AnalogueGain"),
        "colour_gains": last_metadata.get("ColourGains"),
    }


# ---------- focus and light ----------

def frame_with(controls):
    """Set these controls and return a frame that was really taken with them."""
    camera.set_controls(controls)
    # new settings take a few frames to reach the sensor. throw frames away until the frame's own
    # metadata says the new exposure is in (5 % or 50 us off is fine, the sensor rounds a bit)
    for _ in range(15):
        request = camera.capture_request(wait=2)
        exposure = request.get_metadata()["ExposureTime"]
        if abs(exposure - controls["ExposureTime"]) <= 0.05 * controls["ExposureTime"] + 50:
            frame = request.make_array("main")
            request.release()
            return frame
        request.release()
    raise RuntimeError("the new exposure never reached the camera")


def expose_on_background():
    """Find the exposure that makes the empty background TARGET_LEVEL bright, with as little gain as possible."""
    # auto white balance on an empty slide = the lamp's own colour, so keep those colour gains.
    # after /calibrate the gains come from the tables instead, those are measured on the raw picture
    settled = camera.capture_metadata(wait=2)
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


def lock():
    # do it on an EMPTY bright part of the slide: then the light is set by the lamp, not by
    # how many cells happen to be in view, and every sample gets the same settings
    with camera_lock:
        values = expose_on_background()
        use_lock(values)
        camera.set_controls(locked_controls)
    LOCK_FILE.write_text(json.dumps(values))
    return camera_settings()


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
    return camera_settings()


def set_values(values):
    """TEMP, for the test board on the Scan page: set camera values by hand. Gone again after a restart."""
    controls = {}
    for name in ("Brightness", "Contrast", "Saturation", "Sharpness"):
        if name in values:
            controls[name] = float(values[name])
    if "ExposureTime" in values:
        controls.update(AeEnable=False, ExposureTime=int(values["ExposureTime"]))  # own exposure = auto has to be off
    if "AnalogueGain" in values:
        controls.update(AeEnable=False, AnalogueGain=float(values["AnalogueGain"]))
    if "ColourGains" in values:
        red, blue = values["ColourGains"]
        controls.update(AwbEnable=False, ColourGains=(float(red), float(blue)))  # own colour = auto white balance off
    with camera_lock:
        # in the configs too, so the full photo is taken with the same values as the live view
        for config in (stream_config, still_config):
            config["controls"].update(controls)
        camera.set_controls(controls)
    return {"ok": True, "set": controls}


def uncalibrate():
    # back to the default colours (openflexure's tables). restart, the camera only reads tuning when it opens
    MIKO_TUNING_FILE.unlink(missing_ok=True)
    LOCK_FILE.unlink(missing_ok=True)
    restart_soon()
    return {"ok": True, "message": "Colour correction removed. Miko restarts, back in about 5 seconds."}


def reset_sharpness():
    focus["best"] = 0.0
    focus["worst"] = float("inf")
    focus["passed_peak"] = False
    return {"ok": True}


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
            camera.capture_request(wait=5).release()  # new settings take a few frames, throw those away
        # 2 bytes per pixel so view as uint16. rows can have padding at the end, cut that off
        raw = camera.capture_array("raw", wait=5).view(np.uint16)[:, :STILL_SIZE[0]]
        raw = raw.astype(np.float32) - 64  # 64 = black, the sensor never goes lower
        # brightest bit at 400 of the ~960 left: bright but far from clipping. openflexure uses 400 too
        level = max(float(np.percentile(raw, 99.9)), 1.0)
        if abs(level - 400) < 20:
            break
        # raw has no gamma, double exposure = double level. max 1 s, the longest the v2 does
        exposure = min(exposure * min(400 / level, 8.0), 1_000_000)
    if level < 200:
        raise RuntimeError("too dark for colour correction: is the lamp on and the slide empty?")
    return raw


def blocks_of(colour):
    # 12 x 16 blocks with the mean of each, the pi 4 tables are always that size
    h = colour.shape[0] // 12
    w = colour.shape[1] // 16
    # same reshape trick as in sharpness_of, the last few pixels that don't fit are dropped
    return colour[: h * 12, : w * 16].reshape(12, h, 16, w).mean(axis=(1, 3))


def rounded(table):
    return [round(float(x), 3) for x in table.flatten()]


def calibrate():
    # do it on an EMPTY bright part of the slide, same as the lock
    raw = in_mode(raw_config, white_photo)

    # the sensor is a grid of 2x2: blue green / green red. every second pixel = one colour.
    # at least 1, so a black block can't divide by 0 and put infinity in the tables
    blue = np.maximum(blocks_of(raw[0::2, 0::2]), 1.0)
    green = np.maximum((blocks_of(raw[0::2, 1::2]) + blocks_of(raw[1::2, 0::2])) / 2, 1.0)
    red = np.maximum(blocks_of(raw[1::2, 1::2]), 1.0)

    # start from the stock noir file every time, not from an old calibration
    new = Picamera2.load_tuning_file(TUNING_FILE)
    shading = Picamera2.find_tuning_algo(new, "rpi.alsc")
    shading["luminance_lut"] = rounded(green.max() / green)  # dark corners boosted up to the brightest bit
    shading["calibrations_Cr"] = [{"ct": 5000, "table": rounded(green / red)}]  # red as strong as green everywhere
    shading["calibrations_Cb"] = [{"ct": 5000, "table": rounded(green / blue)}]
    shading["luminance_strength"] = 1.0  # stock only uses 70 % of the brightness fix
    shading["n_iter"] = 0  # dont let the camera change our tables by itself
    fixed_settings(new)
    MIKO_TUNING_FILE.write_text(json.dumps(new, indent=2))

    # the old lock was made without the correction, so its wrong now
    LOCK_FILE.unlink(missing_ok=True)
    restart_soon()  # the camera only reads the new tuning file when it opens
    return {"ok": True, "message": "Miko restarts to load the colour correction, back in about 5 seconds. "
                                   "Then lock the light again."}


def info():
    # ok = camera open and the focus thread got a frame in the last 3 seconds, so it really works
    camera_ok = camera_error is None and time.time() - focus["time"] < 3
    calibrated_at = None
    if MIKO_TUNING_FILE.exists():
        calibrated_at = datetime.fromtimestamp(MIKO_TUNING_FILE.stat().st_mtime).isoformat(timespec="minutes")
    return {
        "ok": camera_ok,
        "camera_error": camera_error,
        "calibrated": TABLE_GAINS is not None,
        "calibrated_at": calibrated_at,
        **camera_settings(),
    }


def run_text(*command):
    # the output of a command, or why it failed. only for /network, so a missing tool never crashes anything
    try:
        return subprocess.run(command, capture_output=True, text=True, timeout=3).stdout.strip()
    except Exception as error:
        return f"{type(error).__name__}: {error}"


def network():
    # the cable as the pi sees it, for the connection log on the Scan page (setup.sh sets the cable up)
    try:
        carrier = Path("/sys/class/net/eth0/carrier").read_text().strip() == "1"
    except OSError:
        carrier = False  # reading carrier fails while eth0 is switched off
    active = run_text("nmcli", "-t", "-f", "NAME,DEVICE", "connection", "show", "--active")
    profiles = run_text("nmcli", "-t", "-f", "NAME", "connection", "show")
    return {
        "cable_plugged_in": carrier,
        "eth0_addresses": run_text("ip", "-4", "-o", "addr", "show", "eth0").split("\n"),
        "wlan0_addresses": run_text("ip", "-4", "-o", "addr", "show", "wlan0").split("\n"),
        "miko_cable_profile": "miko-cable" in profiles.split("\n"),
        "miko_cable_active": "miko-cable:eth0" in active.split("\n"),
        "hands_out_addresses": "10.42.0.1" in run_text("pgrep", "-af", "dnsmasq"),
        # who is on the cable now: the laptops that got an address from the pi
        "leases": run_text("sh", "-c", "cat /var/lib/NetworkManager/dnsmasq-eth0.leases 2>/dev/null").split("\n"),
    }


# ---------- the web server ----------
# python's own http.server, like picamera2's mjpeg_server example: nothing to install

# address -> function that returns json. these answer GET
GET_JSON = {"/sharpness": lambda: {"score": focus["score"], "passed_peak": focus["passed_peak"], "hint": focus["hint"]},
            "/info": info, "/network": network}
# and these answer POST
POST_JSON = {"/sharpness/reset": reset_sharpness, "/lock": lock, "/unlock": unlock, "/calibrate": calibrate,
             "/uncalibrate": uncalibrate}


class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        self.answer(GET_JSON)

    def do_POST(self):
        self.answer(POST_JSON)

    def answer(self, json_routes):
        path = self.path.split("?")[0]  # the Scan page adds ?t=... to the stream, that's not part of the address
        # everything except /info and /network needs the camera. one check here instead of one in each function
        if camera_error is not None and path not in ("/info", "/network"):
            return self.send_json({"ok": False, "error": camera_error}, 503)
        try:
            if path in json_routes:
                return self.send_json(json_routes[path]())
            if self.command == "POST" and path == "/set":
                # the only address with something in the request: json with the values to set
                body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
                return self.send_json(set_values(json.loads(body)))
            if self.command == "GET" and path == "/stream":
                return self.send_stream()
            if self.command == "GET" and path == "/still.jpg":
                return self.send_still()
            self.send_json({"ok": False, "error": f"no address {path}"}, 404)
        except Exception as error:
            self.send_json({"ok": False, "error": f"{type(error).__name__}: {error}"}, 500)

    def start(self, status, content_type, headers=None):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        # lets the web app (another address/port) fetch from here with javascript
        self.send_header("Access-Control-Allow-Origin", "*")
        for name, value in (headers or {}).items():
            self.send_header(name, value)

    def send_json(self, data, status=200):
        body = json.dumps(data).encode()
        self.start(status, "application/json", {"Content-Length": str(len(body))})
        self.end_headers()
        self.wfile.write(body)

    def send_still(self):
        sharpness_now = focus["score"]  # read before, the photo itself pauses the focus thread
        jpeg = take_full_jpeg()
        # the sharpness rides along as a header, so the back-end gets it in the same request
        self.start(200, "image/jpeg", {"Content-Length": str(len(jpeg)), "X-Sharpness": str(sharpness_now)})
        self.end_headers()
        self.wfile.write(jpeg)

    def send_stream(self):
        # multipart = the browser swaps in each new jpeg, which looks like video
        self.start(200, "multipart/x-mixed-replace; boundary=frame", {"Cache-Control": "no-cache"})
        self.end_headers()
        # send every frame straight away, don't wait to fill up a packet
        self.connection.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        # keep at most about 2 frames waiting to be sent. on a slow connection the write below then
        # waits, and the next round takes the newest frame: old frames get skipped instead of shown late
        self.connection.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, 32768)
        # chrome only shows a picture when the start of the next one arrives. so the start of the next
        # picture goes right behind each jpeg, otherwise every frame shows one frame late
        next_part = b"--frame\r\nContent-Type: image/jpeg\r\n\r\n"
        try:
            self.wfile.write(next_part)
            while True:
                jpeg = newest_jpeg()
                if jpeg is None:
                    continue  # camera hasn't made its first frame yet
                self.wfile.write(jpeg + b"\r\n" + next_part)
        except (BrokenPipeError, ConnectionResetError):
            pass  # the browser closed the page, nothing wrong

    def log_message(self, format, *args):
        pass  # the Scan page asks twice a second, printing every request would flood the log


if __name__ == "__main__":
    # daemon = stops together with the server
    threading.Thread(target=keep_camera_open, daemon=True).start()
    threading.Thread(target=watch_focus, daemon=True).start()
    server = ThreadingHTTPServer(("0.0.0.0", PORT), Handler)  # 0.0.0.0 = reachable from other computers
    server.daemon_threads = True  # an open stream doesn't keep the server alive after it stops
    print(f"Running on http://0.0.0.0:{PORT}")
    server.serve_forever()
