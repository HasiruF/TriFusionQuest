# Tangible Controller (CO4204 mini project, B2)

Pick up a real box while wearing a Meta Quest 3, and in VR you are holding a sword, a torch or a clipboard. The box carries printed ArUco markers. The app finds them with the headset's own camera and locks the virtual object to the box.

**Group TriFusion**, Department of Computer Engineering, University of Sri Jayewardenepura

|Member|Index number|
|-|-|
|W. H. R. Fonseka|22/ENG/163|
|W. P. A. Amarasekara|22/ENG/162|
|K. B. G. T. Jayasooriya|22/ENG/081|

**Demo video (2 minutes):** https://drive.google.com/file/d/1aGfXFDvxVvJno-PMKnJdRQEjCW5b-5Js/view?usp=sharing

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

## Build and run it

1. Install **Unity 6000.3.29f1** with **Android Build Support** (SDK, NDK and OpenJDK).
2. In Unity Hub, add this folder as a project and open it. Wait for the packages to download. This needs internet.
3. Open the scene `Assets/Scenes/SampleScene.unity` (not the one in `Assets/Scenes 1`).
4. In **File > Build Profiles**, select **Android** and switch to it if it is not already active.
5. Connect the headset with the cable, allow USB debugging, and choose **File > Build And Run**.
6. In the headset, allow camera access. The app is also listed under **Apps > Unknown sources**.
7. Look at the box in a bright room until the object appears. The first time, turn the box slowly with a corner facing you so the app learns every side.

A second box with markers 30 to 35 (`docs/shield_box_markers_A4.pdf`) carries a shield. It is optional.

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
|Universal Render Pipeline|17.3.0|Rendering|
|OpenXR Plugin|1.16.1|Headset support|
|Input System|1.20.1|Input|

Exact Unity package versions are in `Packages/manifest.json`.

## Test results

Ten runs with different lighting, positions, movements and two people: **9 of 10 passed**. A run passes if the sword returns to the box within 1 second of any slip. Short slips under 1 second were visible in six of the nine passes, so this is not "no visible drift". The full table is in `docs/test\_runs.csv`.

**Failure (run 9):** hands covered the markers and the sword left the box for more than 1 second. It appears that the app followed the hand covering the markers instead of the hand holding the box. See `docs/run\_9\_failure.png`.

**Known limits:** fast turning, dim light and covered markers cause short slips.

## Work that is not ours

* **Sword model:** "Antique Estoc" from [Poly Haven](https://polyhaven.com/a/antique_estoc), CC0.
* **OpenCV:** Apache License 2.0.
* **Meta XR SDK:** Meta's own licence. Camera access, headset tracking and hand tracking use Meta's ready-made components.
* **Unity template:** the project started from Unity's URP template. `Assets/TutorialInfo`, `Assets/Readme.asset`, `Assets/Settings` and `InputSystem_Actions` come from it.
* **Smoothing:** based on the One Euro filter idea (Casiez, Roussel and Vogel, CHI 2012).
* **Documentation the code follows:**
  * OpenCV 4.10, Detection of ArUco Markers: https://docs.opencv.org/4.10.0/d5/dae/tutorial_aruco_detection.html
  * OpenCV 4.10, Perspective-n-Point pose computation: https://docs.opencv.org/4.10.0/d5/d1f/calib3d_solvePnP.html
  * Meta, Passthrough Camera API in Unity: https://developers.meta.com/horizon/documentation/unity/unity-pca-documentation
  * Meta, PassthroughCameraAccess (MRUK v209): https://developers.meta.com/vr/reference/mruk/v209/class_meta_x_r_passthrough_camera_access/
* **AI help:** code comments, this README and the restructuring of the files for Git were done with help from Claude (Anthropic).
* **AI-made models:** the dungeon, torch and clipboard in `Assets/DemoProps`, and the shield in `Assets/DemoShield`, were made with Claude.

