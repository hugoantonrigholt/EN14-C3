import base64
import io
from functools import lru_cache
from pathlib import Path
from typing import Optional

from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from PIL import Image
from ultralytics import YOLO

MODELS_DIR = Path(__file__).parent / "models"   # put best.pt in here
DEFAULT_MODEL = "best.pt"

# same settings as analysisScript.py (800 is the size the model was trained with in train.py)
CONF = 0.2
IOU = 0.2
IMGSZ = 800
CLASSES = None  # None = every class (Infected and Uninfected). analysisScript.py only used class 0.

# class name in the model -> label name in the Labels table.
# CHECK the "classes:" line the service prints at start-up and fill this in to match.
LABEL_MAP = {"uninfected": "Uninfected", "infected": "Infected"}

# how the picture with the boxes looks (only made when the caller asks for it)
PLOT_LINE_WIDTH = 1   # thickness of the boxes. The text size follows it (1 can be too thin to see)
PLOT_SHOW_CONF = False  # True = also write the confidence next to the class name
PLOT_SHOW_LABELS = True

app = FastAPI(title="Miko ML service")


@lru_cache(maxsize=4)
def get_model(name: str) -> YOLO:
    # .name keeps only the file name, so nobody can ask for a file outside the models folder
    path = MODELS_DIR / Path(name).name
    if not path.exists():
        raise FileNotFoundError(name)
    model = YOLO(str(path))
    print("Loaded", path, "classes:", model.names)
    return model


get_model(DEFAULT_MODEL)  # load the default model once at start-up, not on every photo


# plain "def" (not "async def"): FastAPI runs it in a worker thread, so a slow
# prediction does not freeze the whole service
@app.post("/find-cells")
def find_cells(
    photo: UploadFile = File(...),          # the image file
    umPerPx: float = Form(...),             # from the Lens (not needed for detection yet)
    modelFile: Optional[str] = Form(None),  # which model to use, default best.pt
    markedImage: bool = Form(False),        # true = also send back the picture with the boxes
):
    try:
        model = get_model(modelFile or DEFAULT_MODEL)
    except FileNotFoundError:
        raise HTTPException(status_code=404, detail=f"Model not found: {modelFile}")

    try:
        image = Image.open(io.BytesIO(photo.file.read())).convert("RGB")
    except Exception:
        raise HTTPException(status_code=400, detail="Could not read the photo.")

    result = model.predict(
        source=image, conf=CONF, iou=IOU, imgsz=IMGSZ, classes=CLASSES, verbose=False
    )[0]

    cells = []
    for box in result.boxes:
        x, y, w, h = box.xywh[0].tolist()          # centre x, centre y, width, height
        confidence = float(box.conf[0])
        class_name = model.names[int(box.cls[0])].lower()

        label = LABEL_MAP.get(class_name)
        if label is None:
            continue   # a class the app does not know: leave it out

        cells.append({
            "x": round(x),
            "y": round(y),
            "radius": round((w + h) / 4),          # average of half the width and half the height
            "label": label,
            "confidence": round(confidence, 3),
        })

    counts = {
        "uninfected": sum(1 for c in cells if c["label"] == "Uninfected"),
        "infected": sum(1 for c in cells if c["label"] == "Infected"),
    }
    # shows in the terminal of the ML service: how many boxes the model found, and how many were kept
    print(f"find-cells: {len(result.boxes)} boxes found, {len(cells)} kept, counts {counts}")

    answer = {"cells": cells, "counts": counts}

    if markedImage:
        # the picture with a box around every cell, as a PNG, sent as text (base64)
        drawn = result.plot(line_width=PLOT_LINE_WIDTH, conf=PLOT_SHOW_CONF)   # BGR picture
        buffer = io.BytesIO()
        Image.fromarray(drawn[:, :, ::-1]).save(buffer, format="PNG")          # BGR -> RGB
        answer["markedImage"] = base64.b64encode(buffer.getvalue()).decode("ascii")

    return answer