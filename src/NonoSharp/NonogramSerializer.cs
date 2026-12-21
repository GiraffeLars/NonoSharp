using System.Text;
using System.Text.Json;

using NonoSharp.Exceptions;

namespace NonoSharp
{
    /// <summary>
    /// Serializes and deserializes <see cref="Nonogram"/>s.
    /// </summary>
    public static class NonogramSerializer
    {
        internal const string MAGIC = "NONO"; // To check file format, in ASCII
        internal static int Version { get; } = 0;

        private const int INDENTATION_SPACES = 4; // Number of spaces to use for indentation in JSON output
        private static readonly JsonSerializerOptions jsonSerializerOptions = new() { RespectNullableAnnotations = true };

        /// <summary>
        /// Serializes <paramref name="nonogram"/>. See also <seealso cref="Deserialize(byte[], NonogramOptions?)"/>
        /// </summary>
        /// <param name="nonogram">Nonogram to serialize.</param>
        /// <returns>An array of bytes containing the serialized nonogram.</returns>
        public static byte[] Serialize(Nonogram nonogram)
        {
            ArgumentNullException.ThrowIfNull(nonogram, nameof(nonogram));

            using var ms = SerializeToStream(nonogram.puzzle);
            return ms.ToArray();
        }

        /// <summary>
        /// Serializes <paramref name="nonogram"/> into a <c>Stream</c>. See also <seealso cref="Deserialize(Stream, NonogramOptions?)"/>.
        /// </summary>
        /// <param name="nonogram">Nonogram to serialize.</param>
        /// <returns><c>Stream</c> containing the serialized nonogram.</returns>
        public static Stream SerializeToStream(Nonogram nonogram)
        {
            ArgumentNullException.ThrowIfNull(nonogram, nameof(nonogram));
            return SerializeToStream(nonogram.puzzle);
        }

        /// <summary>
        /// Serializes <paramref name="puzzle"/>.
        /// </summary>
        /// <returns>Array of bytes which represent a serialized PuzzleDefinition and can be reconstructed to be equal to this instance</returns>
        /// <exception cref="PuzzleSerializationFailedException">Thrown when serialization fails. 
        /// For example, when the given title is too long, or an I/O exception occurs</exception>
        /// <returns>Serialized puzzle in an array of bytes</returns>
        internal static MemoryStream SerializeToStream(PuzzleDefinition puzzle)
        {
            int totalCells;
            try
            {
                totalCells = checked(puzzle.Width * puzzle.Height);
            }
            catch (OverflowException)
            {
                throw new PuzzleSerializationFailedException("This puzzle is too large to serialize!");
            }

            var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

            bw.Write(Encoding.ASCII.GetBytes(MAGIC));
            bw.Write(Version);

            if (puzzle.Title != null && puzzle.Title.Length > PuzzleDefinition.MAX_TITLE_LENGTH)
            {
                throw new PuzzleSerializationFailedException($"The title is too long! " +
                    $"Should be at most {PuzzleDefinition.MAX_TITLE_LENGTH} characters!");
            }

            try
            {
                bw.Write(puzzle.Title ?? "");

                bw.Write(puzzle.Width);
                bw.Write(puzzle.Height);

                bw.Write(ConvertPuzzleSolutionToBytes(puzzle, totalCells));
            }
            catch (IOException e)
            {
                throw new PuzzleSerializationFailedException("Encountered an I/O error while serializing puzzle!", e);
            }
            catch (ObjectDisposedException e)
            {
                // Shouldn't happen, here for completeness
                throw new PuzzleSerializationFailedException("The BinaryWriter was pre-emptively closed!", e);
            }
            catch (InvalidOperationException)
            {
                throw new PuzzleSerializationFailedException("This is not a serializable puzzle!");
            }
            catch (ArgumentNullException e)
            {
                // Shouldn't happen, here for completeness
                throw new PuzzleSerializationFailedException("Received a null argument!", e);
            }

            ms.Position = 0; // Reset the stream position to the beginning so it can be read from the start
            return ms;
        }

        /// <summary>
        /// Converts <paramref name="puzzle"/>'s solution to bytes.
        /// </summary>
        /// <returns>Byte array of the solution</returns>
        /// <param name="puzzle">Puzzle containing solution to serialize.</param>
        /// <param name="totalCells">Total amount of cells in the puzzle that the solution is part of.</param>
        internal static byte[] ConvertPuzzleSolutionToBytes(PuzzleDefinition puzzle, int totalCells)
        {
            if (puzzle.Solution == null) throw new InvalidOperationException("There is no solution to serialize!");

            // Bools take 1 bit, (standard) integers 32. Depending on the density and dimensions of the puzzle,
            // one can be more optimal for storage space but considering that usually >50% of cells are filled,
            // storing the expected state of each cell seems to be the way to go

            byte[] bytes = new byte[ConvertBitCountToByteCount(totalCells)];

            foreach (CellPosition position in puzzle.Solution)
            {
                int cellIndex = position.X + position.Y * puzzle.Width;
                int byteIndex = cellIndex / 8;

                // Set the solution bit at the byte of its location
                // The byte array reads from left to right. Hence, we need to shift the positive bit
                // with the << operator by 7 - cellIndex%8. This ensures we keep the left to right reading direction.
                bytes[byteIndex] |= (byte)(1 << 7 - cellIndex % 8);
            }
            return bytes;
        }

        /// <summary>
        /// Deserializes <paramref name="stream"/> into a <c>PuzzleDefinition</c>.
        /// </summary>
        /// <remarks>
        /// <paramref name="stream"/> is left open. Do not forget to close it.
        /// </remarks>
        /// <param name="stream">Stream to read.</param>
        /// <returns><c>PuzzleDefinition</c> loaded from <paramref name="stream"/>.</returns>
        /// <exception cref="InvalidFileFormatException">Thrown when the given file format is not supported.</exception>
        /// <exception cref="NotSupportedException">Thrown when the version of the save system is not supported.</exception>
        /// <exception cref="PuzzleDeserializationFailedException">Thrown when the file format is valid, but other issues occur. Usually, there is an
        /// inner exception giving more details.</exception>
        internal static PuzzleDefinition DeserializeToDefinition(Stream stream)
        {
            using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            ValidateMagic(br);

            try
            {
                int readVersion = br.ReadInt32();
                if (readVersion != Version)
                {
                    throw new NotSupportedException(
                        $"The given puzzle's version ({readVersion}) does not match the current version ({Version})!");
                }

                string? readTitle = br.ReadString();
                if (readTitle.Length > PuzzleDefinition.MAX_TITLE_LENGTH)
                {
                    throw new InvalidFileFormatException("The provided file is not supported!");
                }
                else if (readTitle == "")
                {
                    readTitle = null;
                }

                int readWidth = br.ReadInt32();
                int readHeight = br.ReadInt32();

                if (readWidth <= 0 || readHeight <= 0)
                {
                    throw new InvalidFileFormatException("The provided file's puzzle dimensions are invalid!");
                }

                // The expected total of bytes to read for the puzzle. This is the total number of cells (w * h), converted to bytes, rounded up
                int remainingByteCount = ConvertBitCountToByteCount(checked(readWidth * readHeight));

                // Read the bytes of the puzzle. These are the total number of cells converted to bytes, round up
                byte[] remaining = br.ReadBytes(remainingByteCount);

                // Only check if the given input was shorter than expected for a correct file
                // Do not check if there are remaining elements in the stream, as we will not be using them either way
                // and Stream.Position is not supported by all streams
                if (remaining.Length < remainingByteCount)
                {
                    // Check for extra or missing data after the file should have been fully read
                    // If that is the case, this is not a supported file as the dimensions do not match
                    throw new InvalidFileFormatException("The provided file is not supported!");
                }

                HashSet<CellPosition> readSolution = ConvertBytesToSolution(remaining, readWidth, readHeight);
                return new(readWidth, readHeight, readSolution, readTitle);
            }
            catch (InvalidFileFormatException)
            {
                throw;
            }
            catch (NotSupportedException)
            {
                throw;
            }
            catch (ObjectDisposedException e)
            {
                // Shouldn't happen, here for completeness
                throw new PuzzleDeserializationFailedException("The BinaryReader was pre-emptively closed!", e);
            }
            catch (ArgumentNullException e)
            {
                // Shouldn't happen, here for completeness
                throw new PuzzleDeserializationFailedException("Received a null argument!", e);
            }
            catch (EndOfStreamException)
            {
                throw new InvalidFileFormatException("The given puzzle's data is incomplete!");
            }

            catch (OverflowException)
            {
                throw new PuzzleDeserializationFailedException("The puzzle dimensions are too large!");
            }
        }

        /// <summary>
        /// Deserializes <paramref name="serializedPuzzle"/> into a <c>PuzzleDefinition</c>
        /// </summary>
        /// <param name="serializedPuzzle">Puzzle to deserialize</param>
        /// <returns>PuzzleDefinition deserialized from <paramref name="serializedPuzzle"/>.</returns>
        /// <exception cref="InvalidFileFormatException">Thrown when the given file format is not supported</exception>
        /// <exception cref="NotSupportedException">Thrown when the version of the save system is not supported</exception>
        /// <exception cref="PuzzleDeserializationFailedException">Thrown when the file format is valid, but other issues occur. Usually, there is an
        /// inner exception giving more details.</exception>
        internal static PuzzleDefinition DeserializeToDefinition(byte[] serializedPuzzle)
        {
            // A note on asynchronous puzzle deserialization:
            /* As also noted on https://stackoverflow.com/questions/10315316/asynchronous-binaryreader-and-binarywriter-in-net
             * content read/written using BinaryReader/Writer is usually very small. This is also the case for our puzzle format, each cell only taking 1 bit,
             * plus some extra metadata. Loading the file can take longer, and should therefore be loaded before hand using an async read.
             * As the size of this is expected to be small, using blocking Deserialize is fine for now. But as larger files can cause the thread to be blocked, a disclaimer
             * is added in the documentation of the library. 
             * This is also why async reading from a stream is not supported in Serializer, as we'd only make a call to a blocking method in an async method, which is silly */


            using var ms = new MemoryStream(serializedPuzzle);

            return DeserializeToDefinition(ms);
        }

        /// <summary>
        /// Deserializes <paramref name="serializedNonogram"/> into a <c>Nonogram</c>.
        /// </summary>
        /// <returns>A <c>Nonogram</c> instance of the deserialized contents.</returns>
        public static Nonogram Deserialize(byte[] serializedNonogram, NonogramOptions? options = null)
        {
            PuzzleDefinition puzzleDef = DeserializeToDefinition(serializedNonogram);
            return new Nonogram(new Puzzle(puzzleDef), options);
        }

        /// <summary>
        /// Deserializes <paramref name="stream"/> into a <c>Nonogram</c>.
        /// </summary>
        /// <param name="stream">Stream instance containing the Nonogram</param>
        /// <param name="options">The <see cref="NonogramOptions"/> to use. Leave as <c>null</c> to use the default options.</param>
        /// <returns>Nonogram deserialized from <paramref name="stream"/>'s content.</returns>
        public static Nonogram Deserialize(Stream stream, NonogramOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(stream, nameof(stream));
            PuzzleDefinition puzzleDef = DeserializeToDefinition(stream);
            return new Nonogram(new Puzzle(puzzleDef), options);
        }

        /// <summary>
        /// Validates the magic, i.e. the first x bytes taken by <c>MAGIC</c>.
        /// </summary>
        /// <param name="br">BinaryReader to read</param>
        /// <returns>True if successful. Otherwise, exceptions are thrown.</returns>
        /// <exception cref="InvalidFileFormatException">Thrown when the magic is invalid</exception>
        private static bool ValidateMagic(BinaryReader br)
        {
            try
            {
                string readMagic = Encoding.ASCII.GetString(br.ReadBytes(Encoding.ASCII.GetByteCount(MAGIC)));

                if (readMagic != MAGIC)
                {
                    throw new InvalidFileFormatException("The provided file is not supported!");
                }
            }
            catch (Exception e)
            {
                if (e is InvalidFileFormatException)
                {
                    throw;
                }
                // Catch all exceptions possibly thrown by the read magic line
                else if (e is ArgumentException || e is ArgumentNullException || e is DecoderFallbackException
                    || e is IOException || e is ObjectDisposedException || e is ArgumentOutOfRangeException ||
                    e is EncoderFallbackException)
                {
                    throw new InvalidFileFormatException("The provided file is not supported!");
                }
                else
                {
                    // In case of missed exceptions
                    throw;
                }
            }

            return true;
        }

        /// <summary>
        /// Converts bytes to a solution array. Reverse of <see cref="ConvertPuzzleSolutionToBytes"/>
        /// </summary>
        /// <param name="bytes">Array of bytes to convert</param>
        /// <param name="width">Width of the puzzle to convert</param>
        /// <param name="height">Height of the puzzle to convert</param>
        /// <returns>Array of bools where for each location with an expected filled cell, the corresponding index is set</returns>
        /// <exception cref="OverflowException">Thrown when the puzzle dimension are too large to calculate the number of cells</exception>
        internal static HashSet<CellPosition> ConvertBytesToSolution(byte[] bytes, int width, int height)
        {
            int totalCells = checked(width * height);
            HashSet<CellPosition> solutionSet = [];

            for (int i = 0; i < totalCells; i++)
            {
                int byteIndex = i / 8;
                int bitIndex = i % 8;

                byte b = bytes[byteIndex];

                // Check if bit at corresponding position is set (this num is 0 if they do not match, otherwise, this is 2^x)
                if ((b & (byte)(1 << 7 - bitIndex)) != 0)
                {
                    int x = i % width;
                    int y = i / width;
                    solutionSet.Add(new(x, y));
                }
            }
            return solutionSet;
        }



        /// <summary>
        /// Converts <paramref name="count"/> to how many bytes these would take to store, rounded upwards
        /// </summary>
        /// <param name="count">Total amount of bits to convert. To avoid floating point issues, must be non-negative</param>
        /// <returns>The total amount of bytes these bits take. Rounded up.</returns>
        private static int ConvertBitCountToByteCount(int count)
        {
            return (int)Math.Ceiling((double)count / 8);
        }

        /// <summary>
        /// Serializes <paramref name="nonogram"/> into a JSON string. See also <seealso cref="FromJSON(string, NonogramOptions?)"/>.
        /// </summary>
        /// <param name="nonogram">Nonogram to serialize.</param>
        /// <returns>JSON string representing the nonogram.</returns>
        public static string ToJSON(Nonogram nonogram)
        {
            ArgumentNullException.ThrowIfNull(nonogram, nameof(nonogram));
            return ToJSON(nonogram.puzzle);
        }

        internal static string ToJSON(Puzzle puzzle)
        {
            StringBuilder sb = new();
            sb.AppendLine("{");

            if (puzzle.Title != null)
            {
                sb.AppendLine($"    \"title\": \"{puzzle.Title}\",");
            }

            sb.Append("    \"columns\": ");
            sb.Append(ConvertCluesToJSONLists(puzzle.ColumnClues, 1));
            sb.Append("    \"rows\": ");
            sb.Append(ConvertCluesToJSONLists(puzzle.RowClues, 1, trailingComma: false));
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// Converts clues to an JSON array.
        /// </summary>
        /// <param name="clues">The clues to convert.</param>
        /// <param name="indentation">The number of indentation levels to apply to the generated JSON. The first square bracket is not indented.</param>
        /// <param name="trailingComma">Whether to add a trailing comma after the full clues array.</param>
        /// <returns>A formatted JSON array containing the clues in numbers.</returns>
        private static string ConvertCluesToJSONLists(Clues[] clues, int indentation = 0, bool trailingComma = true)
        {
            StringBuilder sb = new();
            sb.AppendLine("[");

            string indentationSpaces = new(' ', INDENTATION_SPACES * (indentation + 1));
            for (int i = 0; i < clues.Length; i++)
            {
                Clues clue = clues[i];
                sb.Append(indentationSpaces);
                sb.Append('[');
                sb.AppendJoin(", ", clues[i].Select(c => c.Number));
                sb.Append(']');
                if (i < clues.Length - 1)
                {
                    sb.Append(',');
                }
                sb.AppendLine();
            }
            sb.Append(' ', INDENTATION_SPACES * indentation);
            sb.Append(']');

            if (trailingComma)
            {
                sb.Append(',');
            }
            sb.AppendLine();

            return sb.ToString();
        }

        /// <summary>
        /// Creates a nonogram from a JSON representation.
        /// </summary>
        /// <param name="json">The JSON representation of the nonogram.</param>
        /// <param name="options">The options to apply to the nonogram, or <c>null</c> to use the default options.</param>
        /// <returns>A <c>Nonogram</c> instance created from the specified JSON representation.</returns>
        /// <exception cref="PuzzleDeserializationFailedException">Thrown when the JSON is invalid or cannot be deserialized.
        /// Refer to the inner-exception for more details.</exception>
        /// <exception cref="PuzzleNotSolvableException">Thrown when the deserialized puzzle is not solvable.</exception>
        public static Nonogram FromJSON(string json, NonogramOptions? options = null)
        {
            Puzzle puzzle = FromJSONToPuzzle(json);
            return new Nonogram(puzzle, options);
        }

        /// <summary>
        /// Creates a nonogram from a JSON representation.
        /// </summary>
        /// <param name="stream">The stream containing the JSON representation of the nonogram.</param>
        /// <param name="options">The options to apply to the nonogram, or <c>null</c> to use the default options.</param>
        /// <returns>A <c>Nonogram</c> instance created from the specified JSON representation.</returns>
        /// <exception cref="PuzzleDeserializationFailedException">Thrown when the JSON is invalid or cannot be deserialized.
        /// Refer to the inner-exception for more details.</exception>
        /// <exception cref="PuzzleNotSolvableException">Thrown when the deserialized puzzle is not solvable.</exception>
        public static Nonogram FromJSON(Stream stream, NonogramOptions? options = null)
        {
            Puzzle puzzle = FromJSONToPuzzle(stream);
            return new Nonogram(puzzle, options);
        }

        /// <summary>
        /// Converts a JSON string to a <c>Puzzle</c>.
        /// </summary>
        /// <param name="json"></param>
        /// <returns>The deserialized puzzle.</returns>
        /// <exception cref="PuzzleDeserializationFailedException">Thrown when the JSON is invalid or cannot be deserialized.
        /// Refer to the inner-exception for more details.</exception>
        /// <exception cref="PuzzleNotSolvableException">Thrown when the deserialized puzzle is not solvable.</exception>
        internal static Puzzle FromJSONToPuzzle(string json)
        {
            JSONNonogramFormat deserialised;
            try
            {
                deserialised = JsonSerializer.Deserialize<JSONNonogramFormat>(json, jsonSerializerOptions)
                    ?? throw new PuzzleDeserializationFailedException("Deserialised JSON was null!");
            }
            catch (Exception e)
            {
                throw new PuzzleDeserializationFailedException("Failed to deserialize JSON!", e);
            }
            return ConvertJSONFormatToPuzzle(deserialised);
        }

        /// <inheritdoc cref="FromJSONToPuzzle(string)"/>
        internal static Puzzle FromJSONToPuzzle(Stream stream)
        {
            JSONNonogramFormat deserialised;
            try
            {
                deserialised = JsonSerializer.Deserialize<JSONNonogramFormat>(stream, jsonSerializerOptions)
                    ?? throw new PuzzleDeserializationFailedException("Deserialised JSON was null!");
            }
            catch (Exception e)
            {
                throw new PuzzleDeserializationFailedException("Failed to deserialize JSON!", e);
            }
            return ConvertJSONFormatToPuzzle(deserialised);
        }


        private static Puzzle ConvertJSONFormatToPuzzle(JSONNonogramFormat deserialised)
        {
            Clues[] columnClues = [.. deserialised.columns.Select(nums => new Clues(nums))];
            Clues[] rowClues = [.. deserialised.rows.Select(nums => new Clues(nums))];


            if (!Solver.IsSolvable(columnClues, rowClues, out var solution))
            {
                throw new PuzzleNotSolvableException("The puzzle contained in the JSON is not solvable!");
            }
            return new(columnClues, rowClues, solution) { Title = deserialised.title };

        }
    }

    internal class JSONNonogramFormat
    {
#pragma warning disable IDE1006 // Ignore naming style for JSON serialization
        public String? title { get; set; }
        public required int[][] columns { get; set; }
        public required int[][] rows { get; set; }
#pragma warning restore IDE1006
    }
}
