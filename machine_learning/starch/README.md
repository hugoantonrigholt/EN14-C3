# Starch granules (showcase demo)

Miko finds and counts starch granules in wheat flour. The model learns from a public dataset first,
then from a few of our own Miko photos.

Miko has no polarising film, so it can't see the cross that tells the two flour types apart.
The demo claim is **"find and count starch granules"**, not "tell flours apart".

Run everything from this folder with the `.venv` of `machine_learning` (it has ultralytics and OpenCV).

## 1. Get the public dataset

1. Make a free Roboflow account.
2. Open the dataset: https://universe.roboflow.com/university-of-santiago-de-compostela/dataset-for-analysing-the-starch-granule-morphology
3. Click **Dataset**, pick **v2**, then **Download**. Choose the format **YOLOv8** (instance segmentation) and **Download zip**.
4. Unzip it, for example to `starch-export`.

```
python make_dataset.py starch-export starch-ready
```

This turns every picture grey with the same contrast fix as the Miko photos, and makes gran_A and gran_B one class: `granule`.

## 2. Train on the public dataset

```
python train.py starch-ready
```

Without a graphics card this takes hours, so run it on **Google Colab** (free GPU). Upload this folder and `starch-ready`, then run the same line there.
The end of the run prints where `best.pt` is (`runs/segment/train/weights/best.pt`).

## 3. Make Miko slides and photos

Mix a pinch of flour into a few spoonfuls of water and shake. Put one drop on a slide, add one drop of Betadine (iodine), and lay a cover slip on top. The granules turn dark blue.
Take 15–20 photos at 40×.

## 4. Check the model on Miko photos

```
python try_photos.py best.pt miko-photos results
```

It prints the granule count per photo and saves each photo with the outlines in `results`. Check by eye whether the outlines sit on the granules.

## 5. If it misses granules: teach it our photos

1. Upload the Miko photos to a new Roboflow project (Instance Segmentation, one class `granule`).
2. Outline the granules. **Smart Polygon** draws an outline with one click per granule.
3. Export as **YOLOv8** and run:

```
python make_dataset.py miko-export miko-ready --brightfield
python train.py miko-ready --start-from best.pt --epochs 30
```

This small run also works without a graphics card. Then do step 4 again with the new `best.pt`.

## What prep.py does

| Step | Why |
|---|---|
| Greyscale | Colour differs between the dataset and Miko |
| Divide by a blurred copy (Miko photos only) | Takes out the uneven LED light |
| Invert (Miko photos only) | Light background becomes dark, like the dataset |
| CLAHE contrast | Brings out faint granule edges |

Source of the dataset: Fdez-Vidal et al. (2024), Food Control 158, 110198. The way they prepared their slides is in Fernández-Canto et al. (2023), Food Control 147, 109597.
