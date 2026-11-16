param(
    [string] $SourceImage = (Join-Path $PSScriptRoot 'Lumenox-brand-original.jpg')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$drawingAssembly = [System.Drawing.Bitmap].Assembly.Location
Add-Type -ReferencedAssemblies $drawingAssembly -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class LumenoxIconWriter
{
    public static void Write(Bitmap source, string path, int[] sizes)
    {
        using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new BinaryWriter(output))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)sizes.Length);

            var frames = new byte[sizes.Length][];
            var offsets = new int[sizes.Length];
            var headerSize = 6 + sizes.Length * 16;
            var nextOffset = headerSize;
            for (var i = 0; i < sizes.Length; i++)
            {
                frames[i] = BuildFrame(source, sizes[i]);
                offsets[i] = nextOffset;
                nextOffset += frames[i].Length;
                writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(frames[i].Length);
                writer.Write(offsets[i]);
            }

            foreach (var frame in frames) writer.Write(frame);
        }
    }

    private static byte[] BuildFrame(Bitmap source, int size)
    {
        using (var resized = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (var graphics = Graphics.FromImage(resized))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(source, new Rectangle(0, 0, size, size));
            }

            var rowBytes = size * 4;
            var maskStride = ((size + 31) / 32) * 4;
            var imageBytes = new byte[rowBytes * size];
            var bits = resized.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < size; y++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), imageBytes, (size - 1 - y) * rowBytes, rowBytes);
            }
            finally { resized.UnlockBits(bits); }

            var xorLength = imageBytes.Length;
            var andLength = maskStride * size;
            using (var stream = new MemoryStream(40 + xorLength + andLength))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(40);
                writer.Write(size);
                writer.Write(size * 2);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(0);
                writer.Write(xorLength + andLength);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(imageBytes);
                writer.Write(new byte[andLength]);
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
'@

if (-not (Test-Path -LiteralPath $SourceImage)) {
    throw "Brand source image not found: $SourceImage"
}

$source = [System.Drawing.Bitmap]::new($SourceImage)
try {
    if ($source.Width -lt 1280 -or $source.Height -lt 1280) {
        throw 'The source image must be at least 1280 x 1280 pixels.'
    }

    # Preserve the supplied artwork separately, then crop the central L emblem
    # for the compact Windows application icon.
    $iconCrop = [System.Drawing.Bitmap]::new(1280, 1280)
    try {
        $graphics = [System.Drawing.Graphics]::FromImage($iconCrop)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.DrawImage(
                $source,
                [System.Drawing.Rectangle]::new(0, 0, 1280, 1280),
                [System.Drawing.Rectangle]::new(384, 150, 1280, 1280),
                [System.Drawing.GraphicsUnit]::Pixel
            )
        }
        finally { $graphics.Dispose() }

        $pngPath = Join-Path $PSScriptRoot 'Lumenox-icon.png'
        $iconPng = [System.Drawing.Bitmap]::new(512, 512)
        try {
            $pngGraphics = [System.Drawing.Graphics]::FromImage($iconPng)
            try {
                $pngGraphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $pngGraphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $pngGraphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $pngGraphics.DrawImage($iconCrop, [System.Drawing.Rectangle]::new(0, 0, 512, 512))
            }
            finally { $pngGraphics.Dispose() }

            $iconPng.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally { $iconPng.Dispose() }
        [LumenoxIconWriter]::Write($iconCrop, (Join-Path $PSScriptRoot 'Lumenox.ico'), @(16, 24, 32, 48, 64, 256))
    }
    finally { $iconCrop.Dispose() }
}
finally { $source.Dispose() }

Write-Host 'Created assets/brand/Lumenox-icon.png and Lumenox.ico.'
