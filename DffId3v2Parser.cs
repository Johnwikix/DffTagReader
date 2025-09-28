using DffTagReader.Model;
using DffTagReader.DecodeMethod;

namespace DffTagReader
{
    public class DffId3v2Parser
    {
        

        /// <summary>
        /// Specifically parses ID3v2 tags within the file (defaulting to the end region) and extracts only picture data.
        /// </summary>
        /// <param name="filePath">DFF file path.</param>
        /// <param name="FromFront">If true, search starts from the beginning of the file; otherwise, it starts from the end region.</param>
        /// <param name="searchBufferLength">The maximum length of the area to search for the ID3 header (default 1MB).</param>
        /// <returns>A structure containing the parsed text tags and pictures.</returns>
        public static Id3v2ParseResult ReadId3v2TagsFromDff(string filePath, bool FromFront = false, int searchBufferLength = 1024 * 1024)
        {
            try
            {
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                {
                    long fileSize = stream.Length;
                    long searchStart = Math.Max(0, fileSize - searchBufferLength);
                    long searchEnd = fileSize;
                    if (FromFront)
                    {
                        searchStart = 0;
                        searchEnd = Math.Min(fileSize, searchBufferLength);
                    }
                    long currentSearchPosition = searchStart;
                    while (currentSearchPosition < searchEnd - 10)
                    {
                        long headerPosition = Method.FindId3v2Header(stream, currentSearchPosition, searchEnd, searchBufferLength);

                        if (headerPosition == -1)
                        {
                            return new Id3v2ParseResult();
                        }

                        stream.Seek(headerPosition, SeekOrigin.Begin);

                        byte[] headerBytes = new byte[10];
                        if (stream.Read(headerBytes, 0, 10) < 10)
                        {
                            currentSearchPosition = headerPosition + 3;
                            continue;
                        }

                        byte majorVersion = headerBytes[3];
                        byte flags = headerBytes[5];

                        if (majorVersion < 2 || majorVersion > 4)
                        {
                            currentSearchPosition = headerPosition + 3;
                            continue;
                        }

                        byte[] sizeBytes = new byte[4];
                        Array.Copy(headerBytes, 6, sizeBytes, 0, 4);

                        int tagDataSize = (majorVersion >= 4) ? Method.DecodeSynchsafeInteger(sizeBytes) : Method.DecodeInteger(sizeBytes);

                        var (textTags, pictures) = Method.ParseId3v2Frames(stream, tagDataSize, majorVersion);

                        return new Id3v2ParseResult
                        {
                            TextTags = textTags,
                            Pictures = pictures
                        };
                    }
                    return new Id3v2ParseResult();
                }
            }
            catch
            {
                return new Id3v2ParseResult();
            }            
        }        
    }
}