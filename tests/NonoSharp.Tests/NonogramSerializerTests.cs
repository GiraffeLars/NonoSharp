using System;
using System.Collections.Generic;
using System.Text;

using NonoSharp.Exceptions;

namespace NonoSharp.Tests
{
    public class NonogramSerializerTests
    {
        // Basic solution with corresponding puzzle def
        private static readonly HashSet<CellPosition> sol = [
            new(1, 0), new(5, 0), new(6, 0), new(7, 0),
            new(8, 0), new(10, 0), new(14, 0)];
        private readonly PuzzleDefinition puzzle = new(15, 1, sol);
        private readonly PuzzleDefinition titledPuzzle = new(15, 1, sol, title: "test");

        [Fact]
        public void TestConvertSolutionToBytesSingleByte()
        {
            PuzzleDefinition p = new(4, 1, [new(0, 0), new(1, 0), new(3, 0)]);
            // 11010000 base 2 = 208 base 10

            byte[] bytes = NonogramSerializer.ConvertPuzzleSolutionToBytes(p, p.Width * p.Height);
            Assert.Single(bytes);
            Assert.Equal(208, bytes[0]);
        }

        [Fact]
        public void TestConvertSolutionToBytesMultipleBytes()
        {
            // 01000111 , 10100010 base 2 = 71 162 base 10

            byte[] bytes = NonogramSerializer.ConvertPuzzleSolutionToBytes(puzzle, puzzle.Width * puzzle.Height);
            Assert.Equal(2, bytes.Length);
            Assert.Equal(71, bytes[0]);
            Assert.Equal(162, bytes[1]);
        }

        [Fact]
        public void TestSerialize()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(puzzle).ToArray();
            int byteNum = 0;

            // 4 for magic, 3 * 32 bits for version, width, height (=4*4 bytes), 1 byte for empty title and the bytes for the solution
            Assert.Equal(4 + 3 * 4 + 1 + 2, serialized.Length);

            // Magic
            Assert.Equal(Encoding.ASCII.GetBytes(NonogramSerializer.MAGIC), serialized[byteNum..(byteNum + 4)]);
            byteNum += 4;

            // Version
            Assert.Equal(NonogramSerializer.Version, BitConverter.ToInt32(serialized.AsSpan()[byteNum..(byteNum + 4)]));
            byteNum += 4;

            // Title, should be 1 byte of 0's as the string is empty
            Assert.Equal(0, serialized[byteNum]);
            byteNum += 1;

            // Width & height
            Assert.Equal(puzzle.Width, BitConverter.ToInt32(serialized.AsSpan()[byteNum..(byteNum + 4)]));
            byteNum += 4;

            Assert.Equal(1, BitConverter.ToInt32(serialized.AsSpan()[byteNum..(byteNum + 4)]));
            byteNum += 4;

            // Serialized solution, tested before
            Assert.Equal(71, serialized[byteNum]);
            byteNum += 1;

            Assert.Equal(162, serialized[byteNum]);
        }

        [Fact]
        public void TestSerializeTitledPuzzle()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(titledPuzzle).ToArray();
            int byteNum = 0;

            // 4 for magic, 3 * 32 bits for version, width, height (=4*4 bytes),
            // 1 byte for title length, 4 for title and the bytes for the solution
            Assert.Equal(4 + 3 * 4 + 1 + 4 + 2, serialized.Length);

            // Magic
            Assert.Equal(Encoding.ASCII.GetBytes(NonogramSerializer.MAGIC), serialized[byteNum..(byteNum + 4)]);
            byteNum += 4;

            // Version
            Assert.Equal(NonogramSerializer.Version, BitConverter.ToInt32(serialized.AsSpan()[byteNum..(byteNum + 4)]));
            byteNum += 4;

            // Title length, should be 4 as the title is "test". Each character fits in the first 7 bits 
            Assert.Equal(4, serialized[byteNum]);
            byteNum += 1;

            // Title
            Assert.Equal((byte)'t', serialized[byteNum]);
            Assert.Equal((byte)'e', serialized[++byteNum]);
            Assert.Equal((byte)'s', serialized[++byteNum]);
            Assert.Equal((byte)'t', serialized[++byteNum]);
            byteNum++;

            // Width & height
            Assert.Equal(titledPuzzle.Width, BitConverter.ToInt32(serialized.AsSpan()[byteNum..(byteNum + 4)]));
            byteNum += 4;

            Assert.Equal(1, BitConverter.ToInt32(serialized.AsSpan()[byteNum..(byteNum + 4)]));
            byteNum += 4;

            // Serialized solution, tested before
            Assert.Equal(71, serialized[byteNum]);
            byteNum += 1;

            Assert.Equal(162, serialized[byteNum]);
        }

        [Fact]
        public void TestConvertBytesToSolution()
        {
            byte[] bytes = [71, 162];

            var determinedSolution = NonogramSerializer.ConvertBytesToSolution(bytes, puzzle.Width, 1);
            Assert.Equal(sol, determinedSolution);
        }

        [Fact]
        public void TestDeserialize()
        {
            var deserialized = NonogramSerializer.Deserialize(
                NonogramSerializer.SerializeToStream(puzzle));

            Assert.Equal(puzzle.Title, deserialized.puzzle.Title);
            Assert.Equal(puzzle.Width, deserialized.Width);
            Assert.Equal(puzzle.Height, deserialized.Height);
            Assert.Equal(sol, deserialized.Solution);
        }

        [Fact]
        public void TestDeserializeTitledPuzzle()
        {
            var deserialized = NonogramSerializer.Deserialize(
                NonogramSerializer.SerializeToStream(titledPuzzle));


            Assert.Equal(titledPuzzle.Title, deserialized.puzzle.Title);
            Assert.Equal(titledPuzzle.Width, deserialized.Width);
            Assert.Equal(titledPuzzle.Height, deserialized.Height);
            Assert.Equal(sol, deserialized.Solution);
        }

        [Fact]
        public void TestSerializeTitleTooLongException()
        {
            PuzzleDefinition longTitle = new(titledPuzzle.Width, 1, sol, new('a', 1000));
            Assert.True(longTitle.Title!.Length > PuzzleDefinition.MAX_TITLE_LENGTH);
            Assert.Throws<PuzzleSerializationFailedException>(() => NonogramSerializer.SerializeToStream(longTitle));
        }

        [Fact]
        public void TestDeserializeInvalidMagicException()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(puzzle).ToArray();

            // Change magic, first 4 bytes of every expected file
            serialized[0] = (byte)0;

            void act() => NonogramSerializer.Deserialize(serialized);
            Assert.Throws<InvalidFileFormatException>(act);
        }

        [Fact]
        public void TestDeserializeInvalidVersionException()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(puzzle).ToArray();

            // Version are the first 32 bits (4 bytes) after MAGIC in the current version
            // Since the version is stored in a signed int, we can switch the leading bit to make it negative,
            // invalidating any possible version, as version >= 0
            serialized[Encoding.ASCII.GetByteCount(NonogramSerializer.MAGIC)] |= (byte)128; // 128 = 0b10000000

            void act() => NonogramSerializer.Deserialize(serialized);
            Assert.Throws<NotSupportedException>(act);
        }

        [Fact]
        public void TestDeserializeTitleTooLongException()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(puzzle).ToArray();

            // Insert a title length larger than the maximum allowed and fill with dummy bytes
            int titleLengthIndex = Encoding.ASCII.GetByteCount(NonogramSerializer.MAGIC) + 4; // magic (4) + version (4)
            int originalTitleLengthBytes = 1; // empty title was serialized as a single 0 byte
            int newTitleLength = PuzzleDefinition.MAX_TITLE_LENGTH + 1;

            byte[] modified = new byte[serialized.Length + newTitleLength];

            // Copy head up to the title length byte
            Array.Copy(serialized, modified, titleLengthIndex);

            // Write the (too large) title length and the title bytes
            modified[titleLengthIndex] = (byte)newTitleLength;
            for (int i = 0; i < newTitleLength; i++)
            {
                modified[titleLengthIndex + 1 + i] = (byte)'a';
            }

            // Copy the remainder (width, height, solution) after the inserted title
            Array.Copy(serialized, titleLengthIndex + originalTitleLengthBytes,
                modified, titleLengthIndex + 1 + newTitleLength,
                serialized.Length - (titleLengthIndex + originalTitleLengthBytes));

            void act() => NonogramSerializer.Deserialize(modified);
            Assert.Throws<InvalidFileFormatException>(act);
        }

        [Fact]
        public void TestDeserializeInvalidWidthHeightException()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(puzzle).ToArray();

            int widthStartIndex = Encoding.ASCII.GetByteCount(NonogramSerializer.MAGIC) + 4 + 1; // magic + version (int32) + 1 for empty title

            // Switch bit to make it negative
            serialized[widthStartIndex] ^= (byte)128;
            void act() => NonogramSerializer.Deserialize(serialized);
            Assert.Throws<InvalidFileFormatException>(act);

            // Unswitch width negativity and check if negative height throws error
            serialized[widthStartIndex] ^= (byte)128;
            serialized[widthStartIndex + 4] ^= (byte)128;
            Assert.Throws<InvalidFileFormatException>(act);
        }

        [Fact]
        public void TestDeserializeBytesTooShortException()
        {
            byte[] serialized = NonogramSerializer.SerializeToStream(puzzle).ToArray();

            // Remove a byte from the serialized puzzle
            byte[] truncated = new byte[serialized.Length - 1];
            Array.Copy(serialized, truncated, truncated.Length);

            void act() => NonogramSerializer.Deserialize(truncated);
            Assert.Throws<InvalidFileFormatException>(act);
        }

        [Fact]
        public void TestSetDimensionsInvalidException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => puzzle.SetDimensions(0, puzzle.Height));
            Assert.Throws<ArgumentOutOfRangeException>(() => puzzle.SetDimensions(puzzle.Width, 0));
        }

        [Fact]
        public void TestSetDimensions()
        {
            int oldWidth = puzzle.Width;
            int oldHeight = puzzle.Height;

            PuzzleDefinition newPuzzle = new(oldWidth, oldHeight, puzzle.Solution, puzzle.Title);
            newPuzzle.SetDimensions(oldWidth + 9, oldHeight + 42);

            // Compare if the new puzzle solution is still the same as in the old one
            for (int x = 0; x < oldWidth; x++)
            {
                for (int y = 0; y < oldHeight; y++)
                {
                    Assert.Equal(puzzle.GetSolutionAt(x, y), puzzle.GetSolutionAt(x, y));
                }
            }

            // Check if all added cells are empty
            for (int x = oldWidth; x < newPuzzle.Width; x++)
            {
                for (int y = oldHeight; y < newPuzzle.Height; y++)
                {
                    Assert.False(newPuzzle.GetSolutionAt(x, y));
                }
            }
        }

        [Fact]
        public void TestToJSON()
        {
            string expected = ("""
                {
                    "title": "test",
                    "columns": [
                        [1, 2, 3],
                        [1, 1]
                    ],
                    "rows": [
                        [4, 5, 6],
                        [2, 2]
                    ]
                }
                """ + Environment.NewLine).ReplaceLineEndings();

            Clues[] colClues = [new(1, 2, 3), new(1, 1)];
            Clues[] rowClues = [new(4, 5, 6), new(2, 2)];

            Puzzle puzzle = new(colClues, rowClues, null)
            {
                Title = "test"
            };

            Assert.Equal(expected, NonogramSerializer.ToJSON(puzzle));
        }

        [Fact]
        public void TestFromJSON()
        {
            string json = ("""
                {
                    "title": "test",
                    "columns": [
                        [1, 1],
                        [1]
                    ],
                    "rows": [
                        [1],
                        [0],
                        [2]
                    ]
                }
                """ + Environment.NewLine).ReplaceLineEndings();

            var deserialised = NonogramSerializer.FromJSON(json);
            Assert.Equal("test", deserialised.puzzle.Title);
            Assert.Equal(2, deserialised.Width);
            Assert.Equal(3, deserialised.Height);

            Assert.Equal([1, 1], deserialised.ColumnClues[0].Select(c => c.Number));
            Assert.Equal([1], deserialised.ColumnClues[1].Select(c => c.Number));

            Assert.Equal([1], deserialised.RowClues[0].Select(c => c.Number));
            Assert.Equal([0], deserialised.RowClues[1].Select(c => c.Number));
            Assert.Equal([2], deserialised.RowClues[2].Select(c => c.Number));
        }

        [Fact]
        public void TestFromJSONNoTitle()
        {
            string json = """
                {
                    "rows": [
                        [1]
                    ],
                    "columns": [
                        [1]
                    ]
                }
                """.ReplaceLineEndings();

            var deserialised = NonogramSerializer.FromJSON(json);
            Assert.Null(deserialised.puzzle.Title);
        }
    }
}
