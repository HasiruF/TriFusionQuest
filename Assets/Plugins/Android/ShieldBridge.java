package com.trifusion.tangible;

import org.opencv.calib3d.Calib3d;
import org.opencv.core.Core;
import org.opencv.core.CvType;
import org.opencv.core.Mat;
import org.opencv.core.MatOfDouble;
import org.opencv.core.MatOfPoint2f;
import org.opencv.core.MatOfPoint3f;
import org.opencv.core.Point;
import org.opencv.core.Point3;
import org.opencv.objdetect.ArucoDetector;
import org.opencv.objdetect.DetectorParameters;
import org.opencv.objdetect.Objdetect;

import java.util.ArrayList;
import java.util.List;

/**
 * Finds the shield box markers in one greyscale camera image and returns their 3D poses.
 *
 * A copy of MarkerBridge with its own memory, because the two run at the same time on different threads.
 *
 * Result layout: [count, then 11 numbers per marker]
 *   id, position x y z (metres), "up" axis x y z, "outward" axis x y z, fit error (pixels)
 * All in the OpenCV camera frame: x right, y down, z forward.
 */
public class ShieldBridge {
    private static ArucoDetector detector;
    private static final Mat gray = new Mat();

    public static void init() {
        DetectorParameters p = new DetectorParameters();
        p.set_cornerRefinementMethod(Objdetect.CORNER_REFINE_SUBPIX);
        // On our own headset frames this took detection from 24% to 84% at no extra cost.
        p.set_polygonalApproxAccuracyRate(0.1);
        detector = new ArucoDetector(
                Objdetect.getPredefinedDictionary(Objdetect.DICT_4X4_50), p);
    }

    public static float[] detect(byte[] pixels, int w, int h, boolean flip,
                                 double fx, double fy, double cx, double cy,
                                 double size, int firstId, int lastId) {
        gray.create(h, w, CvType.CV_8UC1);
        gray.put(0, 0, pixels);
        if (flip) Core.flip(gray, gray, 0);

        List<Mat> corners = new ArrayList<>();
        Mat ids = new Mat();
        detector.detectMarkers(gray, corners, ids);

        Mat k = Mat.eye(3, 3, CvType.CV_64F);
        k.put(0, 0, fx, 0, cx, 0, fy, cy, 0, 0, 1);
        MatOfDouble noDistortion = new MatOfDouble(0, 0, 0, 0, 0);
        double s = size / 2;
        MatOfPoint3f model = new MatOfPoint3f(
                new Point3(-s, s, 0), new Point3(s, s, 0),
                new Point3(s, -s, 0), new Point3(-s, -s, 0));

        List<float[]> found = new ArrayList<>();
        for (int i = 0; i < corners.size(); i++) {
            int id = (int) ids.get(i, 0)[0];
            if (id < firstId || id > lastId) continue;
            Point[] pts = new Point[4];
            for (int c = 0; c < 4; c++) {
                double[] v = corners.get(i).get(0, c);
                pts[c] = new Point(v[0], v[1]);
            }
            MatOfPoint2f image = new MatOfPoint2f(pts);
            Mat rvec = new Mat(), tvec = new Mat(), r = new Mat();
            boolean ok = Calib3d.solvePnP(model, image, k, noDistortion, rvec, tvec,
                    false, Calib3d.SOLVEPNP_IPPE_SQUARE);
            if (ok) {
                Calib3d.Rodrigues(rvec, r);
                MatOfPoint2f back = new MatOfPoint2f();
                Calib3d.projectPoints(model, rvec, tvec, k, noDistortion, back);
                Point[] b = back.toArray();
                double err = 0;
                for (int c = 0; c < 4; c++) err += Math.hypot(b[c].x - pts[c].x, b[c].y - pts[c].y) / 4;
                found.add(new float[]{id,
                        (float) tvec.get(0, 0)[0], (float) tvec.get(1, 0)[0], (float) tvec.get(2, 0)[0],
                        (float) r.get(0, 1)[0], (float) r.get(1, 1)[0], (float) r.get(2, 1)[0],
                        (float) r.get(0, 2)[0], (float) r.get(1, 2)[0], (float) r.get(2, 2)[0],
                        (float) err});
                back.release();
            }
            image.release(); rvec.release(); tvec.release(); r.release();
        }
        for (Mat m : corners) m.release();
        ids.release(); k.release(); noDistortion.release(); model.release();

        float[] out = new float[1 + 11 * found.size()];
        out[0] = found.size();
        for (int i = 0; i < found.size(); i++) System.arraycopy(found.get(i), 0, out, 1 + 11 * i, 11);
        return out;
    }
}
