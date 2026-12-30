# Tangible Controller (CO4204 mini project, B2)

Pick up a real box while wearing a Meta Quest 3, and in VR you are holding a sword, a torch or a clipboard. The box carries printed ArUco markers. The app finds them with the headset's own camera and locks the virtual object to the box.

**Group TriFusion**, Department of Computer Engineering, University of Sri Jayewardenepura

|Member|Index number|
|-|-|
|W. H. R. Fonseka|22/ENG/163|
|W. P. A. Amarasekara|22/ENG/162|
|K. B. G. T. Jayasooriya|22/ENG/081|

## How it works

1. **Camera:** read the Quest 3 passthrough image (1280 x 960) and the headset pose at that moment.
2. **Detect:** find the ArUco markers (dictionary 4x4\_50) with sub-pixel corners, on a separate thread.
3. **Pose:** solve each marker's position and angle from its four corners (`solvePnP`, IPPE\_SQUARE).
4. **Combine:** every visible face votes for one box pose. The app learns where each face sits by itself.
5. **Smooth and predict:** a speed-dependent filter removes shake, and prediction makes up for the camera delay.
6. **Hidden markers:** when no marker is visible, the object follows the hand that was holding it.
7. **Draw:** the virtual object is placed at that pose in the headset's coordinates.

## What you need

* Meta Quest 3 with developer mode on
* Windows PC and a USB-C cable (only to install the app; it runs without the PC)
* A box of about 104 x 73 x 95 mm
* `docs/box\_markers\_A4.pdf` printed at **100%**. A black square must measure **50 mm**.

Glue one marker on each side. Marker **10** is the front, and its top edge points along the sword.

## Run it (quick way)

1. Download the `.apk` from this repository's **Releases** page. TODO: upload it there.
2. Connect the headset, allow USB debugging, then run:

```
   adb install -r TODO.apk
   ```

3. On the headset, open **Apps > Unknown sources > TriFusionQuest** and allow camera access.
4. Look at the box in a bright room until the object appears. The first time, turn the box slowly with a corner facing you so the app learns every side.

## Build it from the source

1. Install **Unity 6000.3.29f1** with **Android Build Support** (SDK, NDK and OpenJDK).
2. Open this folder in Unity Hub and wait for the packages to download.
3. Open the scene. TODO: check this path: `Assets/Scenes 1/SampleScene.unity`
4. Choose **File > Build And Run** with the headset connected.

## Controls

|Button|What it does|
|-|-|
|A or X|Dungeon on or off|
|B or Y|Next object: sword, torch, clipboard|

## Libraries and versions

|Library|Version|Used for|
|-|-|-|
|Unity|6000.3.29f1|App and rendering (Universal Render Pipeline)|
|Meta XR SDK|209|Passthrough camera, headset and hand tracking|
|OpenCV for Android|4.10.0 (`org.opencv:opencv`, from Maven)|Marker detection and pose|

Exact Unity package versions are in `Packages/manifest.json`.

## Test results

Ten runs with different lighting, positions, movements and two people: **9 of 10 passed**. A run passes if the sword returns to the box within 1 second of any slip. Short slips under 1 second were visible in six of the nine passes, so this is not "no visible drift". The full table is in `docs/test\_runs.csv`.

**Failure (run 9):** hands covered the markers and the sword left the box for more than 1 second. It appears that the app followed the hand covering the markers instead of the hand holding the box. See `docs/run\_9\_failure.png`.

**Known limits:** fast turning, dim light and covered markers cause short slips.

## Work that is not ours

* **Sword model:** "Antique Estoc" from [Poly Haven](https://polyhaven.com/a/antique_estoc), CC0.
* **OpenCV:** Apache License 2.0.
* **Meta XR SDK:** Meta's own licence.
* **AI-made models:** the dungeon, torch and clipboard in `Assets/DemoProps`, and the shield in `Assets/DemoShield`, were made with Claude.

