using System;

namespace FingerBridgeApp.Models
{
    public class CaptureResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public byte[]? ImageData { get; set; }
        public byte[]? TemplateData { get; set; }
        public int Quality { get; set; }
        public int NFIQ { get; set; }
    }
}