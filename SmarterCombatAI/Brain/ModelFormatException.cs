using System;

namespace SmarterCombatAI.Brain
{
    /// <summary>
    /// A model folder file that cannot be used: a malformed or truncated weight file, a schema or
    /// model.json that breaks its format, or files that do not belong together. The message starts
    /// with the file's name and says what is wrong with it.
    /// </summary>
    public sealed class ModelFormatException : Exception
    {
        public ModelFormatException(string file, string message)
            : base(file + ": " + message)
        {
            File = file;
        }

        public ModelFormatException(string file, string message, Exception inner)
            : base(file + ": " + message, inner)
        {
            File = file;
        }

        /// <summary>The file (or folder) the error is about, as the caller named it.</summary>
        public string File { get; }
    }
}
