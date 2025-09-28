using DffTagReader.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ZLinq;

namespace DffTagReader.DecodeMethod
{
    public static class Method
    {
        // Core utility function: Decodes a synchsafe integer (Used internally by ID3v2)
        public static int DecodeSynchsafeInteger(byte[] bytes)
        {
            if (bytes.Length != 4) throw new ArgumentException("Synchsafe Integer must be 4 bytes.");
            int size = (bytes[0] << 21) | (bytes[1] << 14) | (bytes[2] << 7) | bytes[3];
            return size;
        }

        // Decodes a regular integer (Used in ID3v2.3 and older versions)
        public static int DecodeInteger(byte[] bytes)
        {
            if (bytes.Length != 4) throw new ArgumentException("Integer must be 4 bytes.");
            return (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
        }

        // Parses a picture frame (APIC/PIC)
        public static Id3v2Picture DecodeApicFrame(byte[] frameData, byte majorVersion)
        {
            try
            {
                if (frameData.Length < 5) return null;

                int offset = 0;

                byte textEncoding = frameData[offset++];
                Encoding encoding = GetEncodingFromByte(textEncoding);

                string mimeType;
                if (majorVersion >= 3)
                {
                    int nullIndex = Array.IndexOf(frameData, (byte)0, offset);
                    if (nullIndex == -1) return null;

                    mimeType = Encoding.ASCII.GetString(frameData, offset, nullIndex - offset);
                    offset = nullIndex + 1;
                }
                else
                {
                    if (offset + 3 > frameData.Length) return null;
                    string imageFormat = Encoding.ASCII.GetString(frameData, offset, 3);
                    mimeType = imageFormat.ToLower() switch
                    {
                        "png" => "image/png",
                        "jpg" => "image/jpeg",
                        "jpeg" => "image/jpeg",
                        _ => $"image/{imageFormat.ToLower()}"
                    };
                    offset += 3;
                }

                if (offset >= frameData.Length) return null;
                byte pictureType = frameData[offset++];

                string description = "";
                if (textEncoding == 1)
                {
                    int nullIndex = -1;
                    for (int i = offset; i < frameData.Length - 1; i += 2)
                    {
                        if (frameData[i] == 0 && frameData[i + 1] == 0)
                        {
                            nullIndex = i;
                            break;
                        }
                    }

                    if (nullIndex != -1)
                    {
                        description = encoding.GetString(frameData, offset, nullIndex - offset);
                        offset = nullIndex + 2;
                    }
                    else
                    {
                        offset = frameData.Length;
                    }
                }
                else
                {
                    int nullIndex = Array.IndexOf(frameData, (byte)0, offset);
                    if (nullIndex != -1)
                    {
                        description = encoding.GetString(frameData, offset, nullIndex - offset);
                        offset = nullIndex + 1;
                    }
                    else
                    {
                        offset = frameData.Length;
                    }
                }

                if (offset >= frameData.Length) return null;

                byte[] imageData = new byte[frameData.Length - offset];
                Array.Copy(frameData, offset, imageData, 0, imageData.Length);

                return new Id3v2Picture
                {
                    MimeType = mimeType,
                    PictureType = pictureType,
                    Description = description.Trim('\0'),
                    ImageData = imageData
                };
            }
            catch {
                return new Id3v2Picture();
            }
        }

        /// <summary>
        /// Specifically parses ID3v2 frame data, processing only text frames and picture frames (APIC/PIC).
        /// </summary>
        /// <param name="stream">The file stream positioned right after the ID3v2 header.</param>
        /// <param name="tagDataSize">The total size of the ID3v2 tag data (excluding the 10-byte header).</param>
        /// <param name="majorVersion">The major version of the ID3v2 tag (e.g., 2, 3, or 4).</param>
        /// <returns>A tuple containing a dictionary of text tags and a list of parsed picture objects.</returns>
        public static (Dictionary<string, string> textTags, List<Id3v2Picture> pictures) ParseId3v2Frames(FileStream stream, int tagDataSize, byte majorVersion)
        {
            var textTags = new Dictionary<string, string>();
            var pictures = new List<Id3v2Picture>();
            long startPosition = stream.Position;
            long endPosition = startPosition + tagDataSize;
            long maxLimit = Math.Min(endPosition, stream.Length);

            while (stream.Position < maxLimit - 10)
            {
                long frameStartPosition = stream.Position;

                byte[] frameHeader = new byte[10];
                if (stream.Read(frameHeader, 0, 10) < 10) break;

                string frameId = Encoding.ASCII.GetString(frameHeader, 0, 4);

                if (frameHeader[0] == 0)
                {
                    break;
                }

                if (!IsValidFrameId(frameId))
                {
                    break;
                }

                byte[] frameSizeBytes = new byte[4];
                Array.Copy(frameHeader, 4, frameSizeBytes, 0, 4);

                int frameSize;
                if (majorVersion >= 4)
                {
                    frameSize = DecodeSynchsafeInteger(frameSizeBytes);
                }
                else
                {
                    frameSize = DecodeInteger(frameSizeBytes);
                }

                byte[] frameFlags = new byte[2];
                Array.Copy(frameHeader, 8, frameFlags, 0, 2);

                if (IsTextFrame(frameId) && frameSize > 50)
                {
                    int detectedSize = DetectActualFrameSize(stream, frameSize, endPosition);
                    if (detectedSize > 0 && detectedSize != frameSize)
                    {
                        frameSize = detectedSize;
                    }
                }

                long maxReasonableSize = endPosition - stream.Position;
                if (frameSize <= 0 || frameSize > maxReasonableSize || frameSize > tagDataSize)
                {
                    break;
                }

                if (stream.Position + frameSize > endPosition)
                {
                    break;
                }

                byte[] frameData = new byte[frameSize];
                int actualRead = stream.Read(frameData, 0, frameSize);
                if (actualRead < frameSize)
                {
                    break;
                }

                if (frameId == "APIC" || frameId == "PIC")
                {
                    if (actualRead == frameSize)
                    {
                        var picture = DecodeApicFrame(frameData, majorVersion);
                        if (picture != null)
                        {
                            pictures.Add(picture);
                        }
                    }
                    else
                    {
                        break;
                    }
                }
                else if (IsTextFrame(frameId))
                {
                    string value = DecodeTextFrame(frameData);
                    textTags[frameId] = value;
                }

                if (stream.Position > maxLimit)
                {
                    break;
                }
            }

            return (textTags, pictures);
        }

        // Simplified text frame decoding function (ID3v2 internal)
        public static string DecodeTextFrame(byte[] frameData)
        {
            if (frameData.Length == 0) return string.Empty;

            byte encodingByte = frameData[0];
            Encoding encoding = GetEncodingFromByte(encodingByte);

            string text = encoding.GetString(frameData, 1, frameData.Length - 1).Trim('\0');
            return text;
        }

        // Maps the ID3v2 encoding byte to a System.Text.Encoding object
        public static Encoding GetEncodingFromByte(byte encodingByte)
        {
            Encoding encoding = Encoding.GetEncoding("ISO-8859-1");

            switch (encodingByte)
            {
                case 1: encoding = Encoding.Unicode; break;
                case 3: encoding = Encoding.UTF8; break;
            }
            return encoding;
        }
        // --- Core: Search for ID3v2 Header within a file region ---
        public static long FindId3v2Header(FileStream stream, long startOffset, long endOffset, long searchBufferLength = 4 * 1024 * 1024)
        {
            try
            {
                long searchLength = endOffset - startOffset;
                if (searchLength < 10) return -1;

                int bufferSize = (int)Math.Min(searchLength, searchBufferLength);
                byte[] buffer = new byte[bufferSize];
                stream.Seek(startOffset, SeekOrigin.Begin);
                int bytesRead = stream.Read(buffer, 0, bufferSize);

                if (bytesRead < 3) return -1;

                for (int i = 0; i <= bytesRead - 3; i++)
                {
                    if (buffer[i] == 'I' && buffer[i + 1] == 'D' && buffer[i + 2] == '3')
                    {
                        return startOffset + i;
                    }
                }
            }
            catch {
                return -1;
            }
            return -1;
        }

        // Checks if a frame ID is a standard text frame (T***, excluding TXXX)
        public static bool IsTextFrame(string frameId)
        {
            if (string.IsNullOrEmpty(frameId))
                return false;
            return frameId.StartsWith("T") && !frameId.Equals("TXXX");
        }

        // Validates a 4-character frame ID
        public static bool IsValidFrameId(string frameId)
        {
            if (string.IsNullOrEmpty(frameId) || frameId.Length != 4)
                return false;

            foreach (char c in frameId)
            {
                if (c == 0 || c == 0xFF)
                    return false;

                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                    return false;
            }

            return true;
        }

        // Tries to detect the actual frame size by searching for the next valid frame ID
        public static int DetectActualFrameSize(FileStream stream, int declaredSize, long endPosition)
        {
            long currentPos = stream.Position;
            long maxSearchPos = Math.Min(currentPos + declaredSize, endPosition - 4);

            try
            {
                for (long searchPos = currentPos + 10; searchPos <= maxSearchPos - 4; searchPos++)
                {
                    stream.Seek(searchPos, SeekOrigin.Begin);

                    byte[] potentialFrameId = new byte[4];
                    if (stream.Read(potentialFrameId, 0, 4) == 4)
                    {
                        string frameId = Encoding.ASCII.GetString(potentialFrameId);

                        if (IsValidFrameId(frameId) && IsKnownFrameId(frameId))
                        {
                            int actualSize = (int)(searchPos - currentPos);
                            stream.Seek(currentPos, SeekOrigin.Begin);
                            return actualSize;
                        }
                    }
                }
            }
            finally {
                stream.Seek(currentPos, SeekOrigin.Begin);                
            }
            return -1;
        }

        // Checks if the frame ID is one of the commonly known ID3v2 frame IDs
        public static bool IsKnownFrameId(string frameId)
        {
            string[] knownFrameIds = {
                "TALB", "TBPM", "TCOM", "TCON", "TCOP", "TDAT", "TDLY", "TENC", "TEXT", "TFLT",
                "TIME", "TIT1", "TIT2", "TIT3", "TKEY", "TLAN", "TLEN", "TMED", "TOAL", "TOFN",
                "TOLY", "TOPE", "TORY", "TOWN", "TPE1", "TPE2", "TPE3", "TPE4", "TPOS", "TPUB",
                "TRCK", "TRDA", "TRSN", "TRSO", "TSIZ", "TSRC", "TSSE", "TYER", "TXXX",
                "APIC", "COMM", "GEOB", "PCNT", "POPM", "PRIV", "SYLT", "USLT", "WCOM", "WCOP",
                "WOAF", "WOAR", "WOAS", "WORS", "WPAY", "WPUB", "WXXX"
            };

            return knownFrameIds.AsValueEnumerable().Contains(frameId);
        }


    }
}
