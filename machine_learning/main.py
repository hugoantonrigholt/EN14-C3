import base64
import io
from pathlib import Path

from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from PIL import Image
from ultralytics import YOLO

app = FastAPI()
model = YOLO(Path(__file__).parent / "models" / "best.pt")   # loaded once, at start-up


@app.post("/find-cells")
def find_cells(
    photo: UploadFile = File(...),
    umPerPx: float = Form(...),            # sent by the app, not used
    modelFile: str | None = Form(None),    # sent by the app, not used
    markedImage: bool = Form(False),       # true = also send the picture with the boxes
):
    try:
        image = Image.open(photo.file).convert("RGB")
    except Exception:
        raise HTTPException(status_code=400, detail="Could not read the photo.")

    result = model.predict(image, conf=0.45, iou=0.7, imgsz=800, agnostic_nms=True, verbose=False)[0]

    cells = []
    for (x, y, w, h), conf in zip(result.boxes.xywh.tolist(), result.boxes.conf.tolist()):
        cells.append({
            "x": round(x),
            "y": round(y),
            "radius": round((w + h) / 4),
            "label": "granule",
            "confidence": round(conf, 2),
        })

#result should be: cells{"x": 120, "y": 221, "radius": 20, "label": "granule", "confidence": 0.83}

    answer = {"cells": cells, "counts": {"granule": len(cells)}}

    if markedImage:
        drawn = result.plot(labels=False, line_width=1)[:, :, ::-1]   # BGR -> RGB
        buffer = io.BytesIO()
        Image.fromarray(drawn).save(buffer, format="PNG")
        answer["markedImage"] = base64.b64encode(buffer.getvalue()).decode()

    return answer