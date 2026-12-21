using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskCard
{
    [DataContract]
    public sealed class TaskNoteImage
    {
        private const int StoredLongEdge = 3200;
        private const int PreviewLongEdge = 720;
        private const int MaxStoredPngBytes = 48 * 1024 * 1024;
        private const int MaxClipboardPngBytes = 192 * 1024 * 1024;
        private const int MaxClipboardPixels = 128 * 1024 * 1024;
        private static readonly string[] PngFormats = { "PNG", "image/png" };

        [DataMember(Name = "Png", EmitDefaultValue = false)]
        private string png;

        private BitmapSource preview;
        private bool previewLoaded;

        private TaskNoteImage(string png)
        {
            this.png = png;
        }

        internal static bool CanPaste(IDataObject data)
        {
            if (data == null)
                return false;

            try
            {
                foreach (string format in PngFormats)
                    if (data.GetDataPresent(format, false))
                        return true;
                return data.GetDataPresent(DataFormats.Bitmap, true);
            }
            catch (Exception error)
            {
                if (!IsUnreadableImage(error))
                    throw;
                return false;
            }
        }

        internal static TaskNoteImage FromDataObject(IDataObject data)
        {
            if (data == null)
                return null;

            foreach (string format in PngFormats)
            {
                TaskNoteImage image = ReadClipboardImage(data, format, false);
                if (image != null)
                    return image;
            }
            return ReadClipboardImage(data, DataFormats.Bitmap, true);
        }

        internal BitmapSource GetPreview()
        {
            if (previewLoaded)
                return preview;

            previewLoaded = true;
            if (String.IsNullOrEmpty(png) || png.Length > ((MaxStoredPngBytes + 2) / 3) * 4)
                return null;

            try
            {
                using (var stream = new MemoryStream(Convert.FromBase64String(png), false))
                {
                    BitmapSource source = ReadPng(stream);
                    if (Math.Max(source.PixelWidth, source.PixelHeight) > StoredLongEdge)
                        return null;

                    // Cache detached pixels so the preview can outlive the decoding stream.
                    var cached = new WriteableBitmap(Resize(source, PreviewLongEdge));
                    cached.Freeze();
                    preview = cached;
                }
            }
            catch (Exception error)
            {
                if (!IsUnreadableImage(error))
                    throw;
            }
            return preview;
        }

        private static TaskNoteImage ReadClipboardImage(IDataObject data, string format, bool autoConvert)
        {
            try
            {
                if (!data.GetDataPresent(format, autoConvert))
                    return null;

                object value = data.GetData(format, autoConvert);
                var bitmap = value as BitmapSource;
                if (bitmap != null)
                    return Encode(bitmap);

                var bytes = value as byte[];
                if (bytes != null)
                {
                    if (bytes.Length > MaxClipboardPngBytes)
                        return null;
                    using (var source = new MemoryStream(bytes, false))
                        return Encode(ReadPng(source));
                }

                var stream = value as Stream;
                if (stream != null)
                    return ReadClipboardStream(stream);

                var drawingBitmap = value as System.Drawing.Bitmap;
                if (drawingBitmap != null)
                {
                    using (var source = new MemoryStream())
                    {
                        drawingBitmap.Save(source, System.Drawing.Imaging.ImageFormat.Png);
                        source.Position = 0;
                        return Encode(ReadPng(source));
                    }
                }
            }
            catch (Exception error)
            {
                if (!IsUnreadableImage(error))
                    throw;
            }
            return null;
        }

        private static TaskNoteImage ReadClipboardStream(Stream stream)
        {
            if (!stream.CanSeek)
            {
                using (var copy = new MemoryStream())
                {
                    var buffer = new byte[64 * 1024];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        if (copy.Length + read > MaxClipboardPngBytes)
                            return null;
                        copy.Write(buffer, 0, read);
                    }
                    copy.Position = 0;
                    return Encode(ReadPng(copy));
                }
            }

            if (stream.Length > MaxClipboardPngBytes)
                return null;
            long position = stream.Position;
            try
            {
                stream.Position = 0;
                return Encode(ReadPng(stream));
            }
            finally
            {
                stream.Position = position;
            }
        }

        private static BitmapSource ReadPng(Stream stream)
        {
            return new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnDemand).Frames[0];
        }

        private static TaskNoteImage Encode(BitmapSource source)
        {
            if (source.PixelWidth <= 0 || source.PixelHeight <= 0 ||
                (long)source.PixelWidth * source.PixelHeight > MaxClipboardPixels)
                return null;

            BitmapSource normalized = Resize(source, StoredLongEdge);
            if (normalized.Format != PixelFormats.Bgra32)
                normalized = new FormatConvertedBitmap(normalized, PixelFormats.Bgra32, null, 0);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(normalized));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                if (stream.Length > MaxStoredPngBytes)
                    return null;
                return new TaskNoteImage(Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length));
            }
        }

        private static BitmapSource Resize(BitmapSource source, int longEdge)
        {
            int sourceEdge = Math.Max(source.PixelWidth, source.PixelHeight);
            if (sourceEdge <= longEdge)
                return source;

            double scale = (double)longEdge / sourceEdge;
            double width = Math.Max(1, Math.Round(source.PixelWidth * scale));
            double height = Math.Max(1, Math.Round(source.PixelHeight * scale));
            return new TransformedBitmap(source, new ScaleTransform(width / source.PixelWidth, height / source.PixelHeight));
        }

        private static bool IsUnreadableImage(Exception error)
        {
            return error is ExternalException || error is IOException || error is ArgumentException ||
                error is FormatException || error is InvalidOperationException || error is NotSupportedException ||
                error is OverflowException;
        }
    }
}
