if(NOT TARGET OpenCV::opencv_java4)
add_library(OpenCV::opencv_java4 SHARED IMPORTED)
set_target_properties(OpenCV::opencv_java4 PROPERTIES
    IMPORTED_LOCATION "C:/Users/CO PC/.gradle/caches/9.3.1/transforms/44e443791e669f471e04c554b23c87ac/workspace/transformed/jetified-opencv-4.10.0/prefab/modules/opencv_java4/libs/android.arm64-v8a/libopencv_java4.so"
    INTERFACE_INCLUDE_DIRECTORIES "C:/Users/CO PC/.gradle/caches/9.3.1/transforms/44e443791e669f471e04c554b23c87ac/workspace/transformed/jetified-opencv-4.10.0/prefab/modules/opencv_java4/include"
    INTERFACE_LINK_LIBRARIES ""
)
endif()

