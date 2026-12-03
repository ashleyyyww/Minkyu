using JNISharp.NativeInterface;
using MelonLoader;

namespace Minkyu.LoaderFixes;

internal static class LoadingProgress
{
    internal static void Report(string message, int progress)
    {
        try
        {
            using var unity = JNI.FindClass("com/unity3d/player/UnityPlayer");
            using var activity = JNI.GetStaticObjectField<JObject>(unity, JNI.GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;"));
            using var activityClass = JNI.GetObjectClass(activity);
            using var classLoader = JNI.CallObjectMethod<JObject>(activity, JNI.GetMethodID(activityClass, "getClassLoader", "()Ljava/lang/ClassLoader;"));
            using var loaderClass = JNI.GetObjectClass(classLoader);
            using var name = JNI.NewString("app.minkyu.loader.LoadingOverlay");
            using var overlay = JNI.CallObjectMethod<JClass>(classLoader, JNI.GetMethodID(loaderClass, "loadClass", "(Ljava/lang/String;)Ljava/lang/Class;"), new JValue(name));
            using var text = JNI.NewString(message);
            JNI.CallStaticVoidMethod(overlay, JNI.GetStaticMethodID(overlay, "update", "(Landroid/app/Activity;Ljava/lang/String;I)V"), new JValue(activity), new JValue(text), new JValue(progress));
            if (JNI.ExceptionCheck())
            {
                var error = JNI.ExceptionOccurred();
                JNI.ExceptionClear();
                MelonLogger.Warning("MK_LOADING_UI " + error.GetMessage());
            }
        }
        catch (Exception ex) { MelonLogger.Warning("MK_LOADING_UI " + ex.Message); }
    }
}
