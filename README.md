# Tangible Controller

CO4204 Computer Vision and Image Processing, mini project B2.

Hold a real box while wearing a Meta Quest 3, and in VR you are holding a sword, a torch or a clipboard. The box has a printed ArUco marker on each side and no electronics. The app finds the markers with the headset's own camera and locks the virtual object to the box. Everything runs on the headset.

## Team

Group TriFusion, Department of Computer Engineering, University of Sri Jayewardenepura

| Member | Index number |
| - | - |
| W. P. A. Amarasekara | 22/ENG/162 |
| W. H. R. Fonseka | 22/ENG/163 |
| K. B. G. T. Jayasooriya | 22/ENG/081 |

## What it does

* The object moves and turns with the box, and stays where it is when the box is put down.
* It switches between a sword, a torch and a clipboard.
* It starts in a virtual dungeon. One button shows the real room instead.
* When the markers are hidden, the object follows the hand that was holding the box.
* A second box with its own markers can carry a shield, with sparks and a clang when the sword or torch touches it.

## How it works

1. Capture: read a 1280 x 960 passthrough image, with the camera pose and time.
2. Detect: find the markers (dictionary `DICT_4X4_50`) and refine their corners to sub-pixel accuracy, on a separate thread.
3. Pose: solve each marker's position and angle from its four corners (`solvePnP`, `IPPE_SQUARE`).
4. Room: combine that with the camera pose to place the marker in the room.
5. Average: every visible face votes for one box pose. Faces seen at a better angle and with less error count for more. The app learns where each face sits, so the box does not need measuring.
6. Smooth: a speed-adaptive low-pass filter removes shake when the box is still and lags less when it moves.
7. Predict: the pose is moved forward to make up for the camera delay.
8. Hand fallback: after 0.25 s with no marker, the object follows the wrist that was holding the box, for up to 4 s after the last marker.
9. Draw: the sword, torch or clipboard is drawn at that pose.

## What you need

* Meta Quest 3 with developer mode on
* A Windows PC and a USB-C cable, only to install the app
* A box of about 104 x 73 x 95 mm
* [`docs/box_markers_A4.pdf`](docs/box_markers_A4.pdf) printed at 100%. A black square must measure 50 mm.

Glue one marker (IDs 10 to 15) on each side. Marker 10 is the front, and its top edge points along the sword.

For the optional shield box, print [`docs/shield_box_markers_A4.pdf`](docs/shield_box_markers_A4.pdf) (IDs 30 to 35). Marker 30 is the side facing you.

The camera values in `Assets/TangibleBox.cs` were read from our headset.

## Build and run

1. Install Unity 6000.3.29f1 with Android Build Support (SDK, NDK and OpenJDK).
2. In Unity Hub, add this folder as a project and open it. Wait for the packages to download. This needs internet.
3. Open the scene `Assets/Scenes/SampleScene.unity` (not the one in `Assets/Scenes 1`).
4. In File > Build Profiles, select Android and switch to it if it is not already active.
5. Connect the headset with the cable, allow USB debugging, and choose File > Build And Run.
6. In the headset, allow camera access. The app is also listed under Apps > Unknown sources.
7. Look at the box in a bright room until the object appears. The first time, turn the box slowly with a corner facing you so the app learns every side.

## Controls

Use the controller buttons.

| Button | What it does |
| - | - |
| A or X | Dungeon on or off |
| B or Y | Next object: sword, torch, clipboard |

## Where the code is

| Path | Contents |
| - | - |
| `Assets/TangibleBox.cs` | Main tracker: camera, box pose, smoothing, prediction, hand fallback |
| `Assets/Plugins/Android/MarkerBridge.java` | Marker detection and pose with OpenCV |
| `Assets/DemoProps` | Sword, torch, clipboard, dungeon and controls |
| `Assets/DemoShield`, `Assets/Plugins/Android/ShieldBridge.java` | Second box with the shield |
| `Assets/LiveMarkerBox.cs`, `OpenCVProbe.cs`, `FrameSaver.cs`, `HandLogger.cs`, `IntrinsicsTrigger.cs` | Earlier test and measuring scripts, switched off in the scene |
| `docs` | Printable markers, test table, run 9 picture |

## Test results

We made ten runs with different lighting, positions and movements, and two people. A run passes if the sword is back on the box within 1 second of any slip. 9 of 10 passed. Six of those nine still had a slip shorter than 1 second, so there is some visible drift. The table is in [`docs/test_runs.csv`](docs/test_runs.csv).

Measured in one 49.6 s session with the final build:

| Measure | Value |
| - | - |
| Detection time per image | 13.8 ms |
| Delay before prediction | 72 ms |
| Camera images used per second | 23 |
| Jitter when still, raw | 0.62 mm |
| Jitter when still, filtered | 0.21 mm |

Jitter is how much the reading moves while the box is almost still. It is not accuracy, which we did not measure.

### The failed run

In run 9, hands covered the markers and the sword left the box for more than 1 second. The likely cause is that the app followed the covering hand, because its wrist was nearer to the box than the holding one.

![Run 9](docs/run_9_failure.png)

A new rule, which picks the hand that moves with the box, was then added and tested on the shield box. The main box still uses the nearest wrist, and run 9 was not repeated.

## Known limits

* At least one marker has to be visible for an exact pose.
* Fast movement, dim light and covered markers cause short slips.
* Testing was small: ten runs, two people, one room.

## Libraries and versions

| Library | Version | Used for |
| - | - | - |
| Unity | 6000.3.29f1 | App |
| Meta XR SDK | 209 | Passthrough camera, headset and hand tracking |
| OpenCV for Android (`org.opencv:opencv`, from Maven) | 4.10.0 | Marker detection and pose |
| Universal Render Pipeline | 17.3.0 | Rendering |
| OpenXR Plugin | 1.16.1 | Headset support |
| Input System | 1.20.1 | Input |

Exact Unity package versions are in `Packages/manifest.json`.

## Work that is not ours

* Sword model: "Antique Estoc" from [Poly Haven](https://polyhaven.com/a/antique_estoc), CC0.
* OpenCV: Apache License 2.0.
* Meta XR SDK: Meta's own licence. Camera access, headset tracking and hand tracking use Meta's ready-made components.
* Unity template: the project started from Unity's URP template. `Assets/TutorialInfo`, `Assets/Readme.asset`, `Assets/Settings` and `InputSystem_Actions` come from it.
* Smoothing: based on the One Euro filter idea (Casiez, Roussel and Vogel, CHI 2012).
* Documentation the code follows:
  * [OpenCV 4.10, Detection of ArUco Markers](https://docs.opencv.org/4.10.0/d5/dae/tutorial_aruco_detection.html)
  * [OpenCV 4.10, Perspective-n-Point pose computation](https://docs.opencv.org/4.10.0/d5/d1f/calib3d_solvePnP.html)
  * [Meta, Passthrough Camera API in Unity](https://developers.meta.com/horizon/documentation/unity/unity-pca-documentation)
  * [Meta, PassthroughCameraAccess (MRUK v209)](https://developers.meta.com/vr/reference/mruk/v209/class_meta_x_r_passthrough_camera_access/)

## AI help

* The code comments, this README and the restructuring of the files for Git were done with help from Claude (Anthropic).
* The dungeon, torch and clipboard in `Assets/DemoProps`, and the shield in `Assets/DemoShield`, were made with Claude.
