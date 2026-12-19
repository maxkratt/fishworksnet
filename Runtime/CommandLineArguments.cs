using System;

namespace Fishworks.NET
{
    /// <summary>
    /// Reads named values from a process's launch arguments.
    /// </summary>
    /// <remarks>
    /// A flag is written <c>-name value</c> or <c>-name=value</c>, with one or two leading dashes. A token that is a dash followed by anything but a letter, such as
    /// <c>-5</c>, is a value and not a flag.
    /// </remarks>
    internal static class CommandLineArguments
    {
        /// <summary>
        /// Looks a flag up in launch arguments.
        /// </summary>
        /// <param name="arguments">The launch arguments, whose first element is the executable and is ignored.</param>
        /// <param name="flag">The flag name without its dashes. It is compared without regard to case.</param>
        /// <param name="value">The flag's value, or an empty string when the flag is absent or has nothing after it.</param>
        /// <returns><see langword="true"/> when the flag is present, otherwise <see langword="false"/>.</returns>
        /// <remarks>A flag with nothing after it, or followed by another flag, is present with an empty value. The last occurrence wins.</remarks>
        public static bool TryGetValue(string[] arguments, string flag, out string value)
        {
            value = string.Empty;

            if (arguments is null)
                return false;

            bool isFound = false;

            for (int i = 1; i < arguments.Length; i++)
            {
                string token = arguments[i];
                int nameStart = GetNameStart(token);

                if (nameStart < 0)
                    continue;

                int equalsIndex = token.IndexOf('=');
                int nameLength = (equalsIndex < 0 ? token.Length : equalsIndex) - nameStart;

                if (nameLength != flag.Length || string.Compare(token, nameStart, flag, 0, nameLength, StringComparison.OrdinalIgnoreCase) != 0)
                    continue;

                isFound = true;

                if (equalsIndex >= 0)
                    value = token.Substring(equalsIndex + 1);
                else if (i + 1 < arguments.Length && GetNameStart(arguments[i + 1]) < 0)
                    value = arguments[i + 1];
                else
                    value = string.Empty;
            }

            return isFound;
        }

        /// <summary>
        /// Finds where a token's flag name begins.
        /// </summary>
        /// <param name="token">The launch argument.</param>
        /// <returns>The index after the token's one or two leading dashes, or <c>-1</c> when the token is not a flag.</returns>
        private static int GetNameStart(string token)
        {
            if (string.IsNullOrEmpty(token) || token[0] != '-')
                return -1;

            int nameStart = token.Length > 1 && token[1] == '-' ? 2 : 1;

            return nameStart < token.Length && char.IsLetter(token[nameStart]) ? nameStart : -1;
        }
    }
}
