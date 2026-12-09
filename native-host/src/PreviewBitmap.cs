// Copyright (C) 2026 lethargicpillow and AltiumRLoader contributors.
// GPL-3.0-only; additional permission under GPLv3 section 7: see LICENSE-NOTICE.md.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AltiumRLoaderHost
{
    internal static class PreviewBitmap
    {
        internal static Bitmap Decode(string encoded)
        {
            if (encoded.Length > 2800000) throw new InvalidDataException("Preview too large.");
            byte[] b = Convert.FromBase64String(encoded);
            if (b.Length < 33 || b.Length > 2*1024*1024 ||
                !b.AsSpan(0,16).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82}))
                throw new InvalidDataException("Invalid PNG header.");
            uint width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16,4));
            uint height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20,4));
            if (width==0 || height==0 || width>4096 || height>4096 || (ulong)width*height>16_777_216)
                throw new InvalidDataException("Invalid PNG dimensions.");
            using var stream = new MemoryStream(b,false);
            var decoder = new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth != (int)width || frame.PixelHeight != (int)height) throw new InvalidDataException("Dimension mismatch.");
            var pixels = new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
            int stride=checked((int)width*4);
            var buffer=new byte[checked(stride*(int)height)];
            pixels.CopyPixels(buffer,stride,0);
            var bitmap=new Bitmap((int)width,(int)height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var data=bitmap.LockBits(new Rectangle(0,0,(int)width,(int)height),ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    if (Math.Abs((long)data.Stride)<stride) throw new InvalidDataException("Bitmap stride mismatch.");
                    for(int y=0;y<(int)height;y++)
                        Marshal.Copy(buffer,y*stride,IntPtr.Add(data.Scan0,y*data.Stride),stride);
                }
                finally { bitmap.UnlockBits(data); }
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }
    }
}
