using Microsoft.Extensions.FileSystemGlobbing;
using System.IO;


namespace CPUSetSetter.Util
{
    /// <summary>
    /// Checks if absolute paths match with a glob pattern
    /// </summary>
    public sealed class PathGlob
    {
        private readonly Matcher? _matcher; // null when the pattern can never match
        private readonly string? _requiredRoot; // null when the pattern matches on any drive

        public PathGlob(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern))
                return;

            string relativePattern = RuleHelpers.NormalizeSlashes(pattern);
            if (relativePattern.StartsWith(@"*\", StringComparison.Ordinal))
            {
                // Remove a starting wildcard(*\) as it will otherwise cause a false negative
                relativePattern = relativePattern[2..];
            }
            else if (!relativePattern.StartsWith("**", StringComparison.Ordinal))
            {
                _requiredRoot = Path.GetPathRoot(relativePattern);
                if (string.IsNullOrEmpty(_requiredRoot))
                    return; // A pattern not starting with a root, ** or *\ can never be a match

                // The glob matcher only works with patterns without root
                relativePattern = relativePattern[_requiredRoot.Length..];
            }

            try
            {
                Matcher matcher = new(StringComparison.OrdinalIgnoreCase);
                matcher.AddInclude(relativePattern);
                _matcher = matcher;
            }
            catch (ArgumentException ex)
            {
                WindowLogger.Write($"WARNING: The Rule Template '{pattern}' is invalid and will be ignored: {ex.Message}");
            }
        }

        public bool IsMatch(string path)
        {
            if (_matcher is null)
                return false;

            string? pathRoot = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(pathRoot))
                return false;

            if (_requiredRoot is not null && !RuleHelpers.PathsEqual(_requiredRoot, pathRoot))
                return false;

            return _matcher.Match(pathRoot, path).HasMatches;
        }
    }
}
