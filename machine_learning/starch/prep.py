"""Makes Miko photos look like the starch dataset, so one model works on both.

The dataset (University of Santiago de Compostela, Roboflow) was shot under polarised
light: dark background, bright granules. Miko has no polarising film, so its photos are
brightfield: light background, granules dark (with iodine) or pale (without).
Both kinds go through here before training and before every prediction.
"""

import cv2
import numpy as np


def prep(img: np.ndarray, brightfield: bool) -> np.ndarray:
    """img = a BGR picture from cv2.imread. brightfield=True for Miko photos,
    False for the dataset pictures. Returns a grey picture, dark background."""
    gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)

    if brightfield:
        # divide by a very blurred copy = take out the uneven led light
        background = cv2.GaussianBlur(gray, (0, 0), sigmaX=50)
        gray = cv2.divide(gray, background, scale=255)
        gray = 255 - gray  # light background -> dark, like the dataset

    clahe = cv2.createCLAHE(clipLimit=2.0, tileGridSize=(8, 8))
    return clahe.apply(gray)
