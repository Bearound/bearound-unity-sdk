# Unity reaches these types by name through JNI.
-keep class io.bearound.unity.BearoundUnity {
    public *;
}
-keep interface io.bearound.unity.BearoundUnityCallback {
    *;
}
-keep class io.bearound.unity.BearoundInitProvider
