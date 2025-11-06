using System;
using System.Runtime.InteropServices;

namespace FingerBridgeApp.Native
{
    public static class TrustFingerNative
    {
        private const string DllName = "TrustFinger.dll";

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_GlobalInit();

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_GlobalFree();

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_GetDeviceCount(ref int count);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_OpenDevice(ref IntPtr handle, int index);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_CloseDevice(ref IntPtr handle);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_MultiFingerStartAcquisition(
            IntPtr handle,
            MultiFingerParam param,
            ARAFPSCAN_MultiFingerAcquisitionEventsManagerCallback callback
        );

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_MultiFingerStopAcquisition(IntPtr handle);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_Verify(
            IntPtr nHandle,
            int nSecurityLevel,
            [In] byte[] pFeatureData,
            [In] byte[] pTemplateData,
            out int pnSimilarity,
            out int pMmatch);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_ExtractFeatureEx(
            [In] byte[] rawTemplate,
            int templateLength,
            [Out] byte[] featureBuffer,
            ref int featureLength,
            int formatType
        );

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_GeneralizeTemplate(
            [In] byte[] pFeature,
            int nFeatureLen,
            [Out] byte[] pGeneralizeFeature,
            ref int nGeneralizeFeatureLen
        );

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
        public static extern int ARAFPSCAN_GetErrorInfo(int nErrorNo, [Out] byte[] pszErrorInfo);
    }

    public enum EnImgQualityType
    {
        ARATEK_IQ = 0,
        NFIQ1 = 1,
        NFIQ2 = 2,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MultiFingerParam
    {
        public uint OperationType;
        public uint FeatureFormat;
        public uint Duration;
        public uint IQThreshold;
        public uint ConThreshold;
        public uint CutImgW;
        public uint CutImgH;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int ARAFPSCAN_MultiFingerAcquisitionEventsManagerCallback(
        int eventCode,
        IntPtr framePtr,
        int frameWidth,
        int frameHeight,
        IntPtr segmentImageList,
        uint numSegmentImage
    );

    [StructLayout(LayoutKind.Sequential)]
    public class VerifyResult
    {
        public bool IsMatch { get; set; }
        public int Similarity { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SEG_FPInfo_Struct
    {
        public int m_centerY;
        public int m_centerX;
        public int m_centerD;
        public int m_quality;
        public int m_ulY;
        public int m_ulX;
        public int m_urY;
        public int m_urX;
        public int m_llY;
        public int m_llX;
        public int m_lrY;
        public int m_lrX;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FP_SegmentImagDesc
    {
        public uint m_unSubFingerWidth;
        public uint m_unSubFingerHeight;
        public uint m_unFingerTopLeftX;
        public uint m_unFingerTopLeftY;
        public uint m_unRollPostionX;
        public uint m_unQuality;
        public uint m_unFingerPos;
        public uint m_unimgContrast;
        public uint m_unFeatureLength;
        public uint m_unFirLength;
        public IntPtr pSegmentImagePtr;
        public IntPtr pszFeatureData;
        public IntPtr pszFirData;
        public SEG_FPInfo_Struct m_segFpinfo;
    }
}