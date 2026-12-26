using Android.Runtime;
using System;

namespace Sheas_Cealer_Droid.CealVpn;

internal static class CealVpnTProxyBridge
{
    private const string ClassName = "hev/htproxy/TProxyService";

    private static IntPtr classRef;
    private static IntPtr startMethodId;
    private static IntPtr stopMethodId;
    private static IntPtr isRunningMethodId;

    internal static bool IsLoaded => classRef != IntPtr.Zero;

    internal static bool TryLoad()
    {
        if (classRef != IntPtr.Zero)
            return true;

        try
        {
            Java.Lang.Class.ForName("hev.htproxy.TProxyService");

            IntPtr cls = JNIEnv.FindClass(ClassName);

            if (cls == IntPtr.Zero)
            {
                JNIEnv.ExceptionClear();

                return false;
            }

            IntPtr startId = JNIEnv.GetStaticMethodID(cls, "TProxyStartService", "(Ljava/lang/String;I)Z");
            IntPtr stopId = JNIEnv.GetStaticMethodID(cls, "TProxyStopService", "()Z");
            IntPtr isRunningId = JNIEnv.GetStaticMethodID(cls, "TProxyIsRunning", "()Z");

            if (startId == IntPtr.Zero || stopId == IntPtr.Zero || isRunningId == IntPtr.Zero)
            {
                JNIEnv.ExceptionClear();

                return false;
            }

            classRef = cls;
            startMethodId = startId;
            stopMethodId = stopId;
            isRunningMethodId = isRunningId;

            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool StartService(string configPath, int fileDescriptor)
    {
        if (!TryLoad())
            return false;

        IntPtr configPathHandle = IntPtr.Zero;

        try
        {
            configPathHandle = JNIEnv.NewString(configPath);

            bool result = JNIEnv.CallStaticBooleanMethod(classRef, startMethodId, new JValue(configPathHandle), new JValue(fileDescriptor));

            if (JNIEnv.ExceptionOccurred() != IntPtr.Zero)
            {
                JNIEnv.ExceptionClear();

                return false;
            }

            return result;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (configPathHandle != IntPtr.Zero)
                JNIEnv.DeleteLocalRef(configPathHandle);
        }
    }

    internal static bool StopService()
    {
        if (classRef == IntPtr.Zero)
            return false;

        try
        {
            bool result = JNIEnv.CallStaticBooleanMethod(classRef, stopMethodId);

            if (JNIEnv.ExceptionOccurred() != IntPtr.Zero)
            {
                JNIEnv.ExceptionClear();

                return false;
            }

            return result;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsRunning()
    {
        if (classRef == IntPtr.Zero)
            return false;

        try
        {
            bool result = JNIEnv.CallStaticBooleanMethod(classRef, isRunningMethodId);

            if (JNIEnv.ExceptionOccurred() != IntPtr.Zero)
            {
                JNIEnv.ExceptionClear();

                return false;
            }

            return result;
        }
        catch
        {
            return false;
        }
    }
}
