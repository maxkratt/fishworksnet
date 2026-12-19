using NUnit.Framework;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers how <see cref="CommandLineArguments"/> finds a flag's value.
    /// </summary>
    public class CommandLineArgumentsTests
    {
        /// <summary>
        /// Every accepted spelling of a flag yields its value.
        /// </summary>
        /// <param name="commandLine">The arguments after the executable, separated by spaces.</param>
        /// <returns>The value found.</returns>
        [TestCase("-port 27016", ExpectedResult = "27016")]
        [TestCase("--port 27016", ExpectedResult = "27016")]
        [TestCase("-port=27016", ExpectedResult = "27016")]
        [TestCase("--PORT=27016", ExpectedResult = "27016")]
        [TestCase("-port 1 -port 2", ExpectedResult = "2")]
        [TestCase("-port -5", ExpectedResult = "-5")]
        [TestCase("-port -batchmode", ExpectedResult = "")]
        [TestCase("-port", ExpectedResult = "")]
        public string TryGetValue_PresentFlag_ReadsItsValue(string commandLine)
        {
            Assert.That(CommandLineArguments.TryGetValue($"Game.exe {commandLine}".Split(' '), "port", out string value), Is.True);

            return value;
        }

        /// <summary>
        /// A name that only resembles the flag, the flag's name without a dash, and the executable's own place are not the flag.
        /// </summary>
        /// <param name="commandLine">The whole command line, separated by spaces.</param>
        [TestCase("Game.exe -ports 27016")]
        [TestCase("Game.exe -por 27016")]
        [TestCase("Game.exe port 27016")]
        [TestCase("Game.exe")]
        [TestCase("-port=27016")]
        public void TryGetValue_AbsentFlag_IsNotFound(string commandLine)
        {
            Assert.That(CommandLineArguments.TryGetValue(commandLine.Split(' '), "port", out string value), Is.False);
            Assert.That(value, Is.Empty);
        }
    }
}
