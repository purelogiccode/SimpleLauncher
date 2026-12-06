using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Core.Services.FindCoverImage;

/// <summary>
///     Locates cover image files for games using exact name matching and optional Jaro-Winkler fuzzy matching,
///     falling back to a default image when no match is found. Each image folder is indexed once and the
///     index is rebuilt automatically when the folder changes on disk (new games/covers added manually).
/// </summary>
public class FindCoverImageService : IFindCoverImageService
{
    private const double PrefixScale = 0.1;
    private const int MaxPrefixLength = 4;

    // Above this many files the fuzzy scan is restricted to the candidates that share the first
    // character (same threshold as the cover catalog lookup). Small/medium folders keep the
    // original full scan so their matches stay byte-for-byte identical to the previous
    // implementation.
    private const int FuzzyFullScanLimit = 2000;

    private static readonly string GlobalDefaultImagePath =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "images", "default.png");

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly ConcurrentDictionary<string, CoverFolderIndexHolder> _folderIndexes =
        new(PathComparer);
    private readonly string[] _imageExtensions;
    private readonly SettingsManagerService _settings;

    /// <summary>
    ///     Initializes a new instance of the FindCoverImageService class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="settings">The settings manager for reading dynamic matching preferences.</param>
    public FindCoverImageService(IConfiguration configuration,
        SettingsManagerService settings)
    {
        _settings = settings;

        // Cache the extension list: the previous implementation resolved it from configuration
        // (and allocated the fallback array) for every one of the library's games.
        // Read the children directly: GetValue<string[]> returns null when a provider exposes
        // the parent key as an empty scalar (in-memory collections do), which silently made the
        // old code fall back to the defaults.
        var configured = configuration.GetSection("ImageExtensions").GetChildren()
            .Select(child => child.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
        _imageExtensions = (configured.Length > 0 ? configured : [".png", ".jpg", ".jpeg"])
            .Select(NormalizeExtension)
            .ToArray();
    }

    /// <summary>
    ///     Finds the cover image path for a game by exact filename match, then optional fuzzy matching,
    ///     and finally falls back to a system-specific or global default image.
    /// </summary>
    /// <param name="fileNameWithoutExtension">The game filename without its extension.</param>
    /// <param name="systemName">The system name used to resolve the image folder.</param>
    /// <param name="systemImageFolder">Optional explicit image folder path for the system.</param>
    /// <param name="allowFuzzyMatching">
    ///     Whether fuzzy matching may run. Mixed views pass false so fuzzy matching only applies
    ///     inside the selected system.
    /// </param>
    /// <returns>The full path to the matching cover image, or a default image path.</returns>
    public string FindCoverImagePath(string fileNameWithoutExtension, string systemName, string systemImageFolder,
        bool allowFuzzyMatching = true)
    {
        // ROM-derived name: strip any directory components so "../../evil" cannot
        // escape the image folder via Path.Combine (CORE-30).
        fileNameWithoutExtension =
            Path.GetFileName(fileNameWithoutExtension ?? string.Empty);

        var resolvedImageFolder = ResolveImageFolder(systemName, systemImageFolder);

        if (!string.IsNullOrEmpty(resolvedImageFolder) && Directory.Exists(resolvedImageFolder))
        {
            var index = GetFolderIndex(resolvedImageFolder);
            var match = index.Find(fileNameWithoutExtension, _settings.EnableAnnotationStripping,
                _settings.EnableFuzzyMatching && allowFuzzyMatching, _settings.FuzzyMatchingThreshold);
            if (match is not null) return match;

            // Directory timestamps have coarse/lazy granularity on some filesystems (FAT,
            // SMB shares), so a cover added within the same tick can be missing from an
            // otherwise-current index. Probe the requested names directly: a handful of
            // stats instead of a full re-enumeration.
            foreach (var extension in _imageExtensions)
            {
                var directPath = Path.Combine(resolvedImageFolder, fileNameWithoutExtension + extension);
                if (File.Exists(directPath)) return directPath;
            }

            // Fall back to default images
            var defaultSystemImagePath = Path.Combine(resolvedImageFolder, "default.png");
            if (File.Exists(defaultSystemImagePath)) return defaultSystemImagePath;
        }

        return GlobalDefaultImagePath;
    }

    /// <summary>
    ///     Drops every cached folder index. The next lookup rebuilds from disk. Folder indexes also
    ///     validate the directory timestamp on every use, so this is only needed when a caller wants
    ///     an immediate, deterministic refresh (for example after a cover download batch).
    /// </summary>
    public void InvalidateCache()
    {
        _folderIndexes.Clear();
    }

    /// <summary>
    ///     Strips parenthetical annotations (parentheses, square brackets, curly braces) from a filename,
    ///     removing region, language, version, and other metadata tags commonly found in ROM filenames.
    ///     Handles nested brackets and cross-type nesting correctly.
    /// </summary>
    /// <param name="fileName">The filename to clean.</param>
    /// <returns>The filename with annotations removed and trailing whitespace/dots/underscores trimmed.</returns>
    public static string StripAnnotations(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return fileName;

        var result = RemoveBalancedBracketGroups(fileName, '(', ')');
        result = RemoveBalancedBracketGroups(result, '[', ']');
        result = RemoveBalancedBracketGroups(result, '{', '}');
        result = result.Trim().TrimEnd('.', '_', ' ');

        return string.IsNullOrWhiteSpace(result) ? fileName : result;
    }

    /// <summary>
    ///     Calculates the Jaro-Winkler similarity between two strings, returning a value from 0.0 (no match) to 1.0 (exact
    ///     match).
    /// </summary>
    /// <param name="s1">The first string to compare.</param>
    /// <param name="s2">The second string to compare.</param>
    /// <returns>A similarity score between 0.0 and 1.0.</returns>
    public static double CalculateJaroWinklerSimilarity(string s1, string s2)
    {
        if (string.IsNullOrEmpty(s1) || string.IsNullOrEmpty(s2))
            return string.IsNullOrEmpty(s1) == string.IsNullOrEmpty(s2) ? 1.0 : 0.0;

        s1 = s1.ToLowerInvariant();
        s2 = s2.ToLowerInvariant();

        var len1 = s1.Length;
        var len2 = s2.Length;

        // Clamp the match window at zero: for 1-char names the raw formula yields -1,
        // so identical "a"/"a" would score 0.0 (CORE-31).
        var matchDistance = Math.Max(0, Math.Max(len1, len2) / 2 - 1);
        var matches = 0;

        // Short names (the common case) use stack storage; huge library scans call this
        // millions of times and the two bool arrays were the main allocation cost.
        Span<bool> s1Matches = len1 <= 256 ? stackalloc bool[len1] : new bool[len1];
        Span<bool> s2Matches = len2 <= 256 ? stackalloc bool[len2] : new bool[len2];

        for (var i = 0; i < len1; i++)
        {
            var start = Math.Max(0, i - matchDistance);
            var end = Math.Min(len2 - 1, i + matchDistance);

            for (var j = start; j <= end; j++)
            {
                if (s2Matches[j] || s1[i] != s2[j]) continue;

                s1Matches[i] = true;
                s2Matches[j] = true;
                matches++;
                break;
            }
        }

        if (matches == 0) return 0.0;

        var k = 0;
        var transpositions = 0;
        for (var i = 0; i < len1; i++)
        {
            if (!s1Matches[i]) continue;

            while (!s2Matches[k]) k++;

            if (s1[i] != s2[k]) transpositions++;

            k++;
        }

        var jaroDistance =
            ((double)matches / len1 + (double)matches / len2 + (matches - transpositions / 2.0) / matches) / 3.0;

        var prefix = 0;
        for (var i = 0; i < Math.Min(MaxPrefixLength, Math.Min(len1, len2)); i++)
        {
            if (s1[i] == s2[i])
                prefix++;
            else break;
        }

        return jaroDistance + prefix * PrefixScale * (1 - jaroDistance);
    }

    private static string NormalizeExtension(string extension)
    {
        var trimmed = extension.Trim();
        return trimmed.StartsWith('.') ? trimmed : "." + trimmed;
    }

    /// <summary>
    ///     Resolves the image folder for a system. An empty configured folder falls back to
    ///     <c>images/{systemName}</c> beside the application; relative paths and
    ///     <c>%BASEFOLDER%</c> are resolved against the application directory.
    /// </summary>
    /// <param name="systemName">The system name.</param>
    /// <param name="systemImageFolder">The configured system image folder (may be empty).</param>
    /// <returns>The absolute image-folder path.</returns>
    public static string ResolveImageFolder(string systemName, string systemImageFolder)
    {
        if (string.IsNullOrEmpty(systemImageFolder))
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "images", systemName ?? "");

        return PathHelper.ResolveRelativeToAppDirectory(systemImageFolder) ??
               Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "images", systemName ?? "");
    }

    private CoverFolderIndex GetFolderIndex(string folder)
    {
        var holder = _folderIndexes.GetOrAdd(folder, static _ => new CoverFolderIndexHolder());
        return holder.Get(folder, _imageExtensions);
    }

    private static string RemoveBalancedBracketGroups(string input, char open, char close)
    {
        var result = new StringBuilder(input.Length);
        var i = 0;
        while (i < input.Length)
        {
            if (input[i] == open)
            {
                var depth = 1;
                var j = i + 1;
                while (j < input.Length && depth > 0)
                {
                    if (input[j] == open)
                        depth++;
                    else if (input[j] == close) depth--;

                    j++;
                }

                if (depth == 0)
                {
                    // Strip preceding whitespace before the bracket group
                    while (result.Length > 0 && (result[^1] == ' ' || result[^1] == '\t')) result.Length--;

                    i = j;
                    continue;
                }
            }

            result.Append(input[i]);
            i++;
        }

        return result.ToString();
    }

    /// <summary>
    ///     Holds one folder index and rebuilds it when the directory timestamp changes.
    /// </summary>
    private sealed class CoverFolderIndexHolder
    {
        private readonly Lock _lock = new();
        private CoverFolderIndex? _index;

        public CoverFolderIndex Get(string folder, string[] imageExtensions)
        {
            DateTime lastWriteUtc;
            try
            {
                lastWriteUtc = Directory.GetLastWriteTimeUtc(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Folder disappeared or is unreadable: behave like "no covers" instead of
                // destabilizing the whole library scan.
                return CoverFolderIndex.Empty;
            }

            var current = Volatile.Read(ref _index);
            if (current is not null && current.LastWriteUtc == lastWriteUtc) return current;

            lock (_lock)
            {
                current = _index;
                if (current is not null && current.LastWriteUtc == lastWriteUtc) return current;

                current = CoverFolderIndex.Build(folder, imageExtensions, lastWriteUtc, out var complete);

                // Never cache a partial index: a transient IO/permission failure (network
                // share, antivirus) would otherwise stick until the directory timestamp
                // changes, keeping every cover "missing". Serve it for this lookup only;
                // the next call retries.
                if (complete) Volatile.Write(ref _index, current);
                return current;
            }
        }
    }

    /// <summary>
    ///     Immutable index of the cover files in one image folder. Exact and annotation-stripped names are
    ///     dictionary lookups; fuzzy matching iterates the candidate list (or a first-character bucket for
    ///     large folders).
    /// </summary>
    private sealed class CoverFolderIndex
    {
        public static readonly CoverFolderIndex Empty = new(
            DateTime.MinValue,
            [],
            new Dictionary<string, IndexedCover>(PathComparer),
            new Dictionary<string, IndexedCover>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<char, List<IndexedCover>>(),
            new Dictionary<char, List<IndexedCover>>());

        private readonly Dictionary<string, IndexedCover> _exact;
        private readonly List<IndexedCover> _files;
        private readonly Dictionary<char, List<IndexedCover>> _fuzzyByFirstRaw;
        private readonly Dictionary<char, List<IndexedCover>> _fuzzyByFirstStripped;
        private readonly ConcurrentDictionary<FuzzyCacheKey, FuzzyMatch> _fuzzyMatches = new();
        private readonly Dictionary<string, IndexedCover> _stripped;

        private CoverFolderIndex(DateTime lastWriteUtc,
            List<IndexedCover> files,
            Dictionary<string, IndexedCover> exact,
            Dictionary<string, IndexedCover> stripped,
            Dictionary<char, List<IndexedCover>> fuzzyByFirstRaw,
            Dictionary<char, List<IndexedCover>> fuzzyByFirstStripped)
        {
            LastWriteUtc = lastWriteUtc;
            _files = files;
            _exact = exact;
            _stripped = stripped;
            _fuzzyByFirstRaw = fuzzyByFirstRaw;
            _fuzzyByFirstStripped = fuzzyByFirstStripped;
        }

        public DateTime LastWriteUtc { get; }

        public static CoverFolderIndex Build(string folder, string[] imageExtensions, DateTime lastWriteUtc,
            out bool complete)
        {
            complete = true;
            var extensionPriorities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < imageExtensions.Length; i++) extensionPriorities.TryAdd(imageExtensions[i], i);

            var files = new List<IndexedCover>();
            var exact = new Dictionary<string, IndexedCover>(PathComparer);
            var stripped = new Dictionary<string, IndexedCover>(StringComparer.OrdinalIgnoreCase);
            var fuzzyByFirstRaw = new Dictionary<char, List<IndexedCover>>();
            var fuzzyByFirstStripped = new Dictionary<char, List<IndexedCover>>();

            try
            {
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    var extension = Path.GetExtension(file);
                    if (!extensionPriorities.TryGetValue(extension, out var priority)) continue;

                    var name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrEmpty(name)) continue;

                    var strippedName = StripAnnotations(name);
                    var item = new IndexedCover(file, name.ToLowerInvariant(),
                        strippedName.ToLowerInvariant(), priority);
                    files.Add(item);

                    // Extension priority follows the configured ImageExtensions order, matching the
                    // previous "probe .png, then .jpg, then .jpeg" behavior.
                    if (!exact.TryGetValue(name, out var existing) || priority < existing.ExtensionPriority)
                        exact[name] = item;

                    // The previous stripped-name scan returned the first file in enumeration order.
                    stripped.TryAdd(strippedName, item);

                    AddToBucket(fuzzyByFirstRaw, item.RawLower, item);
                    AddToBucket(fuzzyByFirstStripped, item.StrippedLower, item);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The folder changed/disappeared while being indexed; serve the files read
                // so far but do not let the caller cache this partial index.
                complete = false;
            }

            // Large folders select fuzzy candidates by first character and by name length.
            // Sorting each bucket once makes that a binary-search range per game instead of a
            // linear scan over every cover that starts with the same character.
            foreach (var list in fuzzyByFirstRaw.Values)
                list.Sort(static (left, right) => left.RawLower.Length.CompareTo(right.RawLower.Length));
            foreach (var list in fuzzyByFirstStripped.Values)
                list.Sort(static (left, right) => left.StrippedLower.Length.CompareTo(right.StrippedLower.Length));

            return new CoverFolderIndex(lastWriteUtc, files, exact, stripped, fuzzyByFirstRaw, fuzzyByFirstStripped);
        }

        public string? Find(string fileNameWithoutExtension, bool stripAnnotations, bool enableFuzzyMatching,
            double fuzzyThreshold)
        {
            // Exact match
            if (_exact.TryGetValue(fileNameWithoutExtension, out var exact)) return exact.Path;

            if (stripAnnotations)
            {
                var strippedRomName = StripAnnotations(fileNameWithoutExtension);

                // Try an exact match with the stripped ROM name, then match a cover whose
                // filename carries annotations even when the ROM name has none
                // (e.g. ROM "Game" + cover "Game (USA).png").
                if (_exact.TryGetValue(strippedRomName, out var strippedExact)) return strippedExact.Path;

                if (_stripped.TryGetValue(strippedRomName, out var strippedMatch)) return strippedMatch.Path;
            }

            if (!enableFuzzyMatching) return null;

            var lowerRomName = fileNameWithoutExtension.ToLowerInvariant();
            var normalizedRomName = stripAnnotations ? StripAnnotations(lowerRomName) : lowerRomName;

            // Fuzzy matching is by far the most expensive lookup in a large folder and the
            // same names are resolved again on every view refresh. Cache the best candidate
            // and its score per folder index; the threshold is applied per call so changing
            // it does not require recomputing the scan. A rebuilt index starts with a fresh
            // cache, so covers added/removed on disk are still picked up.
            var cacheKey = new FuzzyCacheKey(normalizedRomName, stripAnnotations);
            if (!_fuzzyMatches.TryGetValue(cacheKey, out var match))
            {
                match = ComputeFuzzyMatch(normalizedRomName, stripAnnotations);
                _fuzzyMatches.TryAdd(cacheKey, match);
            }

            return match.Path is not null && match.Similarity >= fuzzyThreshold ? match.Path : null;
        }

        private FuzzyMatch ComputeFuzzyMatch(string normalizedRomName, bool stripAnnotations)
        {
            var candidates = SelectFuzzyCandidates(normalizedRomName, stripAnnotations);
            string? bestMatchPath = null;
            double highestSimilarity = 0;

            for (var index = candidates.Start; index < candidates.Start + candidates.Count; index++)
            {
                var candidate = candidates.Files[index];
                var normalizedFileName = stripAnnotations ? candidate.StrippedLower : candidate.RawLower;

                var similarity = CalculateJaroWinklerSimilarity(normalizedRomName, normalizedFileName);

                if (similarity > highestSimilarity)
                {
                    highestSimilarity = similarity;
                    bestMatchPath = candidate.Path;
                }
            }

            return new FuzzyMatch(bestMatchPath, highestSimilarity);
        }

        private CandidateRange SelectFuzzyCandidates(string normalizedRomName, bool stripAnnotations)
        {
            if (_files.Count <= FuzzyFullScanLimit) return CandidateRange.All(_files);
            if (normalizedRomName.Length == 0) return CandidateRange.None;

            var buckets = stripAnnotations ? _fuzzyByFirstStripped : _fuzzyByFirstRaw;
            if (!buckets.TryGetValue(normalizedRomName[0], out var candidates) || candidates.Count == 0)
                return CandidateRange.None;

            // Jaro-Winkler matches are only meaningful for names of a similar length; keep the
            // historical length tolerance (large folders already applied it per candidate).
            // The buckets are sorted by that length at build time, so a binary search produces
            // the same window without scanning every cover that shares the first character.
            var maxDelta = Math.Max(8, normalizedRomName.Length / 2);
            var start = LowerBound(candidates, normalizedRomName.Length - maxDelta, stripAnnotations);
            var end = LowerBound(candidates, normalizedRomName.Length + maxDelta + 1, stripAnnotations);
            return new CandidateRange(candidates, start, Math.Max(0, end - start));
        }

        private static int LowerBound(List<IndexedCover> candidates, int length, bool stripAnnotations)
        {
            var low = 0;
            var high = candidates.Count;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                var candidateLength = stripAnnotations
                    ? candidates[middle].StrippedLower.Length
                    : candidates[middle].RawLower.Length;
                if (candidateLength < length)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low;
        }

        private readonly record struct CandidateRange(List<IndexedCover> Files, int Start, int Count)
        {
            private static readonly List<IndexedCover> EmptyCandidates = [];
            public static CandidateRange None => new(EmptyCandidates, 0, 0);
            public static CandidateRange All(List<IndexedCover> files) => new(files, 0, files.Count);
        }

        private readonly record struct FuzzyCacheKey(string NormalizedName, bool UseAnnotationStripping);

        private readonly record struct FuzzyMatch(string? Path, double Similarity);

        private static void AddToBucket(Dictionary<char, List<IndexedCover>> buckets, string normalizedName,
            IndexedCover item)
        {
            if (normalizedName.Length == 0) return;

            var first = normalizedName[0];
            if (!buckets.TryGetValue(first, out var list))
            {
                list = [];
                buckets.Add(first, list);
            }

            list.Add(item);
        }
    }

    /// <summary>
    ///     One cover file with its pre-normalized names (the index avoids re-normalizing every file for
    ///     every game lookup).
    /// </summary>
    private sealed record IndexedCover(
        string Path,
        string RawLower,
        string StrippedLower,
        int ExtensionPriority);
}
