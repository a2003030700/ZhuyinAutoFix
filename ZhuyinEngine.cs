using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace ZhuyinAutoFix
{
    public class ZhuyinSyllable
    {
        public string RawKeys { get; set; }
        public string Zhuyin { get; set; }
        public bool HasNonAlphaKey { get; set; }
        public bool IsFirstToneSpace { get; set; }
    }

    public class DetectionResult
    {
        public bool ShouldTrigger { get; set; }
        /// <summary>Full raw keystrokes buffered up to trigger (CompletedRaw + PendingPartialRaw).</summary>
        public string RawText { get; set; }
        /// <summary>Raw keystrokes of the completed syllables that were converted to Chinese.</summary>
        public string CompletedRawText { get; set; }
        /// <summary>Raw keystrokes of an in-progress partial syllable to replay AFTER switching IME to Chinese.</summary>
        public string PendingPartialRaw { get; set; }
        public string ChineseText { get; set; }
        public List<ZhuyinSyllable> Syllables { get; set; }
        public string ZhuyinDisplay { get; set; }
    }

    public class ZhuyinEngine
    {
        // Standard Daqian (大千/微軟注音) keyboard mapping
        private static readonly Dictionary<char, char> InitialMap = new Dictionary<char, char>
        {
            {'1','ㄅ'}, {'q','ㄆ'}, {'a','ㄇ'}, {'z','ㄈ'},
            {'2','ㄉ'}, {'w','ㄊ'}, {'s','ㄋ'}, {'x','ㄌ'},
            {'e','ㄍ'}, {'d','ㄎ'}, {'c','ㄏ'},
            {'r','ㄐ'}, {'f','ㄑ'}, {'v','ㄒ'},
            {'5','ㄓ'}, {'t','ㄔ'}, {'g','ㄕ'}, {'b','ㄖ'},
            {'y','ㄗ'}, {'h','ㄘ'}, {'n','ㄙ'}
        };

        private static readonly Dictionary<char, char> MedialMap = new Dictionary<char, char>
        {
            {'u','ㄧ'}, {'j','ㄨ'}, {'m','ㄩ'}
        };

        private static readonly Dictionary<char, char> RimeMap = new Dictionary<char, char>
        {
            {'8','ㄚ'}, {'i','ㄛ'}, {'k','ㄜ'}, {',','ㄝ'},
            {'9','ㄞ'}, {'o','ㄟ'}, {'l','ㄠ'}, {'.','ㄡ'},
            {'0','ㄢ'}, {'p','ㄣ'}, {';','ㄤ'}, {'/','ㄥ'},
            {'-','ㄦ'}
        };

        private static readonly Dictionary<char, string> ToneMap = new Dictionary<char, string>
        {
            {' ', ""},
            {'6', "ˊ"},
            {'3', "ˇ"},
            {'4', "ˋ"},
            {'7', "˙"}
        };

        // Common short English words / tech abbreviations that could coincidentally parse as a 1st-tone Zhuyin syllable
        private static readonly HashSet<string> CommonEnglishWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "i", "u", "o", "so", "do", "go", "no", "to", "up", "hi", "lo", "yo",
            "ok", "am", "an", "as", "at", "be", "by", "he", "if", "in", "is", "it",
            "me", "my", "of", "on", "or", "us", "we", "all", "and", "are", "but",
            "can", "day", "did", "for", "get", "got", "had", "has", "her", "him",
            "his", "how", "its", "let", "man", "may", "new", "not", "now", "old",
            "one", "our", "out", "put", "run", "say", "see", "she", "the", "too",
            "two", "use", "was", "way", "who", "why", "yes", "you", "sub", "pub",
            "cup", "cut", "fun", "gun", "sun", "sum", "sup", "dup", "rip", "tip",
            "zip", "top", "pop", "cop", "hop", "mop", "sop", "job", "bob", "rob",
            "dog", "log", "fog", "bog", "jog", "box", "fox", "fix", "mix", "six",
            "nil", "oil", "sir", "ski", "sky", "fly", "try", "dry", "cry", "fry",
            // Common tech / chat / country / unit abbreviations
            "ai", "ui", "ux", "co", "jp", "au", "nl", "tl", "gl", "np", "ip", "id",
            "os", "db", "pr", "dm", "pm", "qa", "ci", "cd", "js", "ts", "py", "rs",
            "vs", "dr", "mr", "ms", "st", "rd", "ex", "re", "uk", "eu", "cn", "ca",
            "kr", "sg", "hk", "rm", "vm", "tm", "tp", "hp", "gp", "cp", "dj", "gg",
            "wp", "ez", "ty", "hf", "app", "dev", "ops", "web", "git", "npm", "pip",
            "src", "bin", "lib", "obj", "tmp", "cfg", "env", "api", "sdk", "cli",
            "gui", "ide", "sql", "xml", "csv", "yml", "pdf", "png", "jpg", "gif",
            "svg", "exe", "dll", "tar", "url", "uri", "ssh", "ssl", "tls", "vpn",
            "dns", "tcp", "udp", "cpu", "gpu", "ram", "rom", "ssd", "hdd", "usb",
            "lan", "wan", "al", "el", "cl", "ck"
        };

        // 3+ char tech/chemistry/model tokens that coincidentally match a Zhuyin+digit syllable
        // (Note: 2-char tokens like g4/u3/u4/h3/m3/b4 never trigger alone due to trimmed.Length >= 3,
        // and MUST remain valid inside multi-syllable Chinese phrases like 但是 204g4 / 已經 u3ru/ / 視窗 g4tj; !)
        private static readonly HashSet<string> ExcludedMixedTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mp3", "mp4", "so4", "no3", "po4", "co3", "bo3", "ch3", "nh3", "ch4",
            "x86", "x64", "co2", "h2o", "ps3", "ps4", "k8s", "w3c", "es6", "md5",
            "b52", "f16", "utf8", "css3", "ipv4", "ipv6", "gpt4"
        };

        private static readonly string[] CommonUrlTlds = new string[]
        {
            ".com", ".org", ".net", ".edu", ".gov", ".tw", ".jp", ".cn", ".uk", ".de",
            ".io", ".co", ".be", ".ly", ".me", ".gg", ".ai", ".dev", ".app", ".xyz",
            ".info", ".biz", ".tv", ".cc", ".to", ".gl", ".sh", ".so", ".uk",
            ".html", ".htm", ".php", ".asp", ".jsp", ".exe", ".dll", ".zip", ".pdf",
            ".png", ".jpg", ".jpeg", ".gif", ".svg", ".mp3", ".mp4", ".json", ".yaml", ".yml"
        };

        private readonly Dictionary<string, Tuple<string, double>> _singleDict =
            new Dictionary<string, Tuple<string, double>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Tuple<string, double>> _phraseDict =
            new Dictionary<string, Tuple<string, double>>(StringComparer.Ordinal);

        // Valid prefixes of Mandarin Zhuyin bodies (e.g., "ㄐ", "ㄐㄧ", "ㄐㄧㄣ")
        private readonly HashSet<string> _validBodyPrefixes =
            new HashSet<string>(StringComparer.Ordinal);

        public int SingleCount { get { return _singleDict.Count; } }
        public int PhraseCount { get { return _phraseDict.Count; } }

        // Streaming detector state
        private readonly List<ZhuyinSyllable> _completedSyllables = new List<ZhuyinSyllable>();
        private readonly StringBuilder _currentRaw = new StringBuilder();
        private readonly StringBuilder _tokenHistory = new StringBuilder();
        private char _curInitial = '\0';
        private char _curMedial = '\0';
        private char _curRime = '\0';
        private bool _curLeadingNeutral = false;
        private bool _curHasNonAlpha = false;
        private bool _inInvalidToken = false;
        private bool _tokenHasForbiddenChar = false;
        private bool _hasCapsLockChar = false;
        private readonly StringBuilder _currentWordBuf = new StringBuilder();
        private int _consecutiveEnglishWords = 0;
        private readonly HashSet<string> _sessionIgnoredRaws = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DateTime _suppressUntilUtc = DateTime.MinValue;

        /// <summary>
        /// Trigger mode:
        ///   0 = Instant single-syllable mixed mode (default: e.g. u.3, tj0 , h94, su3, cl3, fu06, or u 284)
        ///   6 = 6-char threshold (including spaces)
        ///   8 = 8-char threshold (including spaces)
        /// </summary>
        public int MinTriggerChars { get; set; }

        public ZhuyinEngine()
        {
            MinTriggerChars = 0; // Instant single-syllable mixed mode by default
            LoadDictionary();
        }

        private void LoadDictionary()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream resStream = asm.GetManifestResourceStream("zhuyin_dict.tsv.gz");
            if (resStream != null)
            {
                using (resStream)
                using (var gz = new GZipStream(resStream, CompressionMode.Decompress))
                using (var reader = new StreamReader(gz, Encoding.UTF8))
                {
                    ParseDictReader(reader);
                }
                return;
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string gzPath = Path.Combine(baseDir, "zhuyin_dict.tsv.gz");
            string tsvPath = Path.Combine(baseDir, "zhuyin_dict.tsv");
            if (File.Exists(gzPath))
            {
                using (var fs = File.OpenRead(gzPath))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                using (var reader = new StreamReader(gz, Encoding.UTF8))
                {
                    ParseDictReader(reader);
                }
            }
            else if (File.Exists(tsvPath))
            {
                using (var reader = new StreamReader(tsvPath, Encoding.UTF8))
                {
                    ParseDictReader(reader);
                }
            }
        }

        private void ParseDictReader(StreamReader reader)
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 2) continue;
                string key = parts[0];
                string val = parts[1];
                double score = 1.0;
                if (parts.Length >= 3)
                {
                    double parsed;
                    if (double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out parsed))
                    {
                        score = parsed;
                    }
                }
                if (key.IndexOf('|') >= 0)
                {
                    _phraseDict[key] = Tuple.Create(val, score);
                }
                else
                {
                    _singleDict[key] = Tuple.Create(val, score);
                    // Register all prefixes of the syllable body (without tone mark)
                    string body = StripTone(key);
                    for (int len = 1; len <= body.Length; len++)
                        _validBodyPrefixes.Add(body.Substring(0, len));
                }
            }
        }

        private static string StripTone(string syl)
        {
            if (string.IsNullOrEmpty(syl)) return "";
            char last = syl[syl.Length - 1];
            if (last == 'ˊ' || last == 'ˇ' || last == 'ˋ' || last == '˙')
                return syl.Substring(0, syl.Length - 1);
            return syl;
        }

        public bool IsValidSyllable(string zhuyin)
        {
            return _singleDict.ContainsKey(zhuyin);
        }

        public bool IsValidBodyPrefix(string body)
        {
            return !string.IsNullOrEmpty(body) && _validBodyPrefixes.Contains(body);
        }

        public static bool IsZhuyinKey(char ch)
        {
            return InitialMap.ContainsKey(ch) || MedialMap.ContainsKey(ch) ||
                   RimeMap.ContainsKey(ch) || ToneMap.ContainsKey(ch);
        }

        public void Reset()
        {
            ResetSyllableBufferOnly();
            _consecutiveEnglishWords = 0;
        }

        private void ResetSyllableBufferOnly()
        {
            _completedSyllables.Clear();
            ClearCurrentSyllable();
            _tokenHistory.Clear();
            _currentWordBuf.Clear();
            _inInvalidToken = false;
            _tokenHasForbiddenChar = false;
            _hasCapsLockChar = false;
        }

        public void AddTemporaryIgnore(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return;
            _sessionIgnoredRaws.Add(rawText.Trim());
        }

        public void SuppressForSeconds(double seconds)
        {
            if (seconds <= 0) return;
            DateTime until = DateTime.UtcNow.AddSeconds(seconds);
            if (until > _suppressUntilUtc)
                _suppressUntilUtc = until;
            Reset();
        }

        public void ClearSuppression()
        {
            _suppressUntilUtc = DateTime.MinValue;
        }

        private void ClearCurrentSyllable()
        {
            _currentRaw.Clear();
            _curInitial = '\0';
            _curMedial = '\0';
            _curRime = '\0';
            _curLeadingNeutral = false;
            _curHasNonAlpha = false;
        }

        public void OnBackspace()
        {
            if (_tokenHistory.Length > 0)
                _tokenHistory.Length--;
            if (_currentWordBuf.Length > 0)
                _currentWordBuf.Length--;

            if (_inInvalidToken)
            {
                // If the user backspaced out a typo (e.g. "suf<BS>3" -> "su3"), recover immediately
                // by re-evaluating the remaining _tokenHistory from scratch!
                string remaining = _tokenHistory.ToString();
                if (string.IsNullOrEmpty(remaining))
                {
                    ResetSyllableBufferOnly();
                    return;
                }
                if (LooksLikeUrlOrPathOrCode(remaining))
                    return;

                bool savedCaps = _hasCapsLockChar;
                int savedEng = _consecutiveEnglishWords;
                ResetSyllableBufferOnly();
                _consecutiveEnglishWords = savedEng;
                for (int i = 0; i < remaining.Length; i++)
                {
                    // Replay remaining characters quietly (no trigger on backspace)
                    FeedCharInternal(remaining[i], savedCaps, false);
                }
                return;
            }

            if (_currentRaw.Length > 0)
            {
                string raw = _currentRaw.ToString();
                raw = raw.Substring(0, raw.Length - 1);
                RebuildCurrentFromRaw(raw);
            }
            else if (_completedSyllables.Count > 0)
            {
                var last = _completedSyllables[_completedSyllables.Count - 1];
                _completedSyllables.RemoveAt(_completedSyllables.Count - 1);
                if (last.RawKeys.Length > 1)
                {
                    string partial = last.RawKeys.Substring(0, last.RawKeys.Length - 1);
                    RebuildCurrentFromRaw(partial);
                }
            }
        }

        private void RebuildCurrentFromRaw(string raw)
        {
            ClearCurrentSyllable();
            foreach (char c in raw)
            {
                if (c == '7' && _currentRaw.Length == 0)
                {
                    _curLeadingNeutral = true;
                    _curHasNonAlpha = true;
                    _currentRaw.Append(c);
                }
                else if (InitialMap.ContainsKey(c))
                {
                    _curInitial = InitialMap[c];
                    if (!char.IsLetter(c)) _curHasNonAlpha = true;
                    _currentRaw.Append(c);
                }
                else if (MedialMap.ContainsKey(c))
                {
                    _curMedial = MedialMap[c];
                    if (!char.IsLetter(c)) _curHasNonAlpha = true;
                    _currentRaw.Append(c);
                }
                else if (RimeMap.ContainsKey(c))
                {
                    _curRime = RimeMap[c];
                    if (!char.IsLetter(c)) _curHasNonAlpha = true;
                    _currentRaw.Append(c);
                }
            }
        }

        public int CurrentBufferLength
        {
            get
            {
                int len = _currentRaw.Length;
                for (int i = 0; i < _completedSyllables.Count; i++)
                    len += _completedSyllables[i].RawKeys.Length;
                return len;
            }
        }

        /// <summary>
        /// Feed one typed character (must be lowercase/unshifted symbol when in English mode).
        /// Triggers as soon as the user has typed >= MinTriggerChars (default 6, including spaces)
        /// of valid Daqian Zhuyin gibberish (with at least 1 completed syllable).
        /// </summary>
        public DetectionResult FeedChar(char ch)
        {
            return FeedChar(ch, false);
        }

        public DetectionResult FeedChar(char ch, bool isCapsLock)
        {
            return FeedCharInternal(ch, isCapsLock, true);
        }

        private DetectionResult FeedCharInternal(char ch, bool isCapsLock, bool allowTrigger)
        {
            if (DateTime.UtcNow < _suppressUntilUtc)
            {
                if (ch == ' ')
                    ResetSyllableBufferOnly();
                return null;
            }

            if (isCapsLock && ch >= 'A' && ch <= 'Z')
                ch = (char)(ch + 32);

            if (isCapsLock && ch != ' ')
                _hasCapsLockChar = true;

            if (ch != '\0')
            {
                // Non-URL sentence delimiter punctuation (e.g. '(', ')', '"', '!', '?') starts a clean token
                // so typing "(su3cl3" or "!u.3" without a space is never permanently locked out.
                // Guard: if current history already looks like a URL/path/code (e.g. "https://a.com?su3"), keep it locked!
                if (IsSentenceDelimiterPunctuation(ch) && !LooksLikeUrlOrPathOrCode(_tokenHistory.ToString()))
                {
                    ResetSyllableBufferOnly();
                    return null;
                }

                _tokenHistory.Append(ch);
                if (_tokenHistory.Length > 48)
                    _tokenHistory.Remove(0, _tokenHistory.Length - 48);

                if (ch != ' ')
                {
                    _currentWordBuf.Append(ch);
                    if (_currentWordBuf.Length > 48)
                        _currentWordBuf.Remove(0, _currentWordBuf.Length - 48);
                }
            }
            else
            {
                _tokenHasForbiddenChar = true;
            }

            // Any uppercase letter or non-Daqian symbol marks this token as forbidden for suffix recovery
            if (ch != '\0' && ch != ' ' && !IsZhuyinKey(ch))
            {
                _tokenHasForbiddenChar = true;
            }

            if (_inInvalidToken)
            {
                if (ch == ' ')
                {
                    // 1) Before discarding on Space, check if the full history ending with Space
                    //    contains a recoverable >=2-syllable strong Zhuyin suffix (e.g. "bugu2jo48 ", "bugu1j42jo ").
                    if (allowTrigger)
                    {
                        DetectionResult recovered = TryRecoverSuffixFromInvalidToken();
                        if (recovered != null && recovered.ShouldTrigger)
                            return recovered;
                    }

                    // 2) Otherwise check if the tail ending with Space is a strong 4-char letter+digit
                    //    1st-tone syllable (e.g. "2jo " in "bugu2jo ") so the very next syllable (e.g. "8 " -> 堆啊)
                    //    can pair with it and trigger cleanly!
                    ZhuyinSyllable carried = TryExtractTrailingStrongFirstToneSyllable();
                    bool wasEnglishWord = IsLikelyEnglishWord(_currentWordBuf.ToString());
                    ResetSyllableBufferOnly();
                    if (carried != null)
                    {
                        _completedSyllables.Add(carried);
                        _consecutiveEnglishWords = 0;
                    }
                    else if (wasEnglishWord)
                    {
                        _consecutiveEnglishWords = Math.Min(_consecutiveEnglishWords + 1, 10);
                    }
                    else
                    {
                        _consecutiveEnglishWords = 0;
                    }
                    return null;
                }
                // Typo / no-space recovery (e.g. "u22842jo4"):
                // Strictly forbidden inside URLs, emails, paths, code, or tokens with uppercase/shifted symbols!
                return allowTrigger ? TryRecoverSuffixFromInvalidToken() : null;
            }

            if (!IsZhuyinKey(ch))
            {
                _completedSyllables.Clear();
                ClearCurrentSyllable();
                _inInvalidToken = true;
                return null;
            }

            // Tone key
            if (ToneMap.ContainsKey(ch))
            {
                if (ch == '7' && _currentRaw.Length == 0)
                {
                    _curLeadingNeutral = true;
                    _curHasNonAlpha = true;
                    _currentRaw.Append(ch);
                    return allowTrigger ? EvaluateTrigger() : null;
                }

                if (_curInitial == '\0' && _curMedial == '\0' && _curRime == '\0')
                {
                    if (ch == ' ')
                        ResetSyllableBufferOnly();
                    else
                    {
                        _completedSyllables.Clear();
                        ClearCurrentSyllable();
                        _inInvalidToken = true;
                    }
                    return null;
                }

                if (_curLeadingNeutral && ch != ' ')
                {
                    _completedSyllables.Clear();
                    ClearCurrentSyllable();
                    _inInvalidToken = true;
                    return null;
                }

                // Never treat standalone single-punctuation + Space ("/ ", "- ", "; ", ". ", ", ") as a Zhuyin syllable!
                // Those are common Markdown/English/code separators (e.g. "foo / x86", "- do", "; bar").
                if (ch == ' ' && _currentRaw.Length == 1 && !char.IsLetterOrDigit(_currentRaw[0]))
                {
                    ResetSyllableBufferOnly();
                    return null;
                }

                string tone = _curLeadingNeutral && ch == ' ' ? "˙" : ToneMap[ch];
                string body = BuildCurrentBody();
                string fullSyl = body + tone;

                if (!IsValidSyllable(fullSyl))
                {
                    if (ch == ' ')
                    {
                        bool wasEnglishWord = IsLikelyEnglishWord(_currentWordBuf.ToString());
                        ResetSyllableBufferOnly();
                        if (wasEnglishWord)
                            _consecutiveEnglishWords = Math.Min(_consecutiveEnglishWords + 1, 10);
                        else
                            _consecutiveEnglishWords = 0;
                    }
                    else
                    {
                        _completedSyllables.Clear();
                        ClearCurrentSyllable();
                        _inInvalidToken = true;
                    }
                    return null;
                }

                _currentRaw.Append(ch);
                bool hasNonAlpha = _curHasNonAlpha || (ch != ' ');
                string completedRaw = _currentRaw.ToString();
                string completedTrimmed = completedRaw.Trim();

                // Never allow known tech/chemistry/model mixed tokens (e.g. "mp3", "mp4", "x86", "so4")
                // to enter _completedSyllables — otherwise "do mp4" or "a mp3" would bypass the 1-syllable filter!
                if (ExcludedMixedTokens.Contains(completedTrimmed))
                {
                    ResetSyllableBufferOnly();
                    return null;
                }

                _completedSyllables.Add(new ZhuyinSyllable
                {
                    RawKeys = completedRaw,
                    Zhuyin = fullSyl,
                    HasNonAlphaKey = hasNonAlpha,
                    IsFirstToneSpace = (ch == ' ' && !_curLeadingNeutral)
                });
                ClearCurrentSyllable();

                if (ch == ' ')
                {
                    string word = _currentWordBuf.ToString();
                    _currentWordBuf.Clear();
                    if (!hasNonAlpha && CommonEnglishWords.Contains(word))
                        _consecutiveEnglishWords = Math.Min(_consecutiveEnglishWords + 1, 10);
                }

                return allowTrigger ? EvaluateTrigger() : null;
            }

            // Initial -> Medial -> Rime strict order
            if (InitialMap.ContainsKey(ch))
            {
                if (_curInitial == '\0' && _curMedial == '\0' && _curRime == '\0')
                {
                    _curInitial = InitialMap[ch];
                    if (!char.IsLetter(ch)) _curHasNonAlpha = true;
                    _currentRaw.Append(ch);
                    return EvaluateOnPartial(allowTrigger);
                }
                _completedSyllables.Clear();
                ClearCurrentSyllable();
                _inInvalidToken = true;
                return null;
            }

            if (MedialMap.ContainsKey(ch))
            {
                if (_curMedial == '\0' && _curRime == '\0')
                {
                    _curMedial = MedialMap[ch];
                    if (!char.IsLetter(ch)) _curHasNonAlpha = true;
                    _currentRaw.Append(ch);
                    return EvaluateOnPartial(allowTrigger);
                }
                _completedSyllables.Clear();
                ClearCurrentSyllable();
                _inInvalidToken = true;
                return null;
            }

            if (RimeMap.ContainsKey(ch))
            {
                if (_curRime == '\0')
                {
                    _curRime = RimeMap[ch];
                    if (!char.IsLetter(ch)) _curHasNonAlpha = true;
                    _currentRaw.Append(ch);
                    return EvaluateOnPartial(allowTrigger);
                }
                _completedSyllables.Clear();
                ClearCurrentSyllable();
                _inInvalidToken = true;
                return null;
            }

            _completedSyllables.Clear();
            ClearCurrentSyllable();
            _inInvalidToken = true;
            return null;
        }

        private static bool IsSentenceDelimiterPunctuation(char c)
        {
            return c == '(' || c == ')' || c == '[' || c == ']' ||
                   c == '{' || c == '}' || c == '"' || c == '!' || c == '?';
        }

        private static bool IsLikelyEnglishWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            if (CommonEnglishWords.Contains(word)) return true;
            if (word.Length < 2) return false;
            for (int i = 0; i < word.Length; i++)
            {
                char c = word[i];
                bool isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '\'';
                if (!isLetter) return false;
            }
            return true;
        }

        private static bool ContainsAsciiLetter(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                    return true;
            }
            return false;
        }

        public static bool LooksLikeUrlOrPathOrCode(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string lower = text.ToLowerInvariant();
            if (lower.IndexOf("://", StringComparison.Ordinal) >= 0 ||
                lower.StartsWith("www.", StringComparison.Ordinal) ||
                lower.StartsWith("http:", StringComparison.Ordinal) ||
                lower.StartsWith("https:", StringComparison.Ordinal) ||
                lower.StartsWith("ftp:", StringComparison.Ordinal) ||
                lower.StartsWith("mailto:", StringComparison.Ordinal))
                return true;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == ':' || c == '@' || c == '\\' || c == '?' || c == '=' || c == '&' ||
                    c == '%' || c == '#' || c == '_' || c == '~' || c == '+' || c == '*' ||
                    c == '(' || c == ')' || c == '[' || c == ']' || c == '{' || c == '}' ||
                    c == '"' || c == '\'' || c == '<' || c == '>' || c == '|' || c == '`')
                    return true;
            }

            // Domain or file-extension pattern: e.g. youtu.be/..., github.com/..., bit.ly/..., foo.exe
            for (int i = 0; i < CommonUrlTlds.Length; i++)
            {
                int pos = lower.IndexOf(CommonUrlTlds[i], StringComparison.Ordinal);
                if (pos > 0)
                {
                    int after = pos + CommonUrlTlds[i].Length;
                    if (after == lower.Length || lower[after] == '/' || lower[after] == ':' || lower[after] == '?' || lower[after] == '#')
                        return true;
                }
            }

            // Generic domain + path pattern: [letter].[letter][letter]/...
            int slashIdx = lower.IndexOf('/');
            if (slashIdx > 2)
            {
                int dotIdx = lower.LastIndexOf('.', slashIdx - 1);
                if (dotIdx > 0 && dotIdx < slashIdx - 1)
                {
                    bool prevAlpha = (lower[dotIdx - 1] >= 'a' && lower[dotIdx - 1] <= 'z') || (lower[dotIdx - 1] >= '0' && lower[dotIdx - 1] <= '9');
                    bool nextAlpha = (lower[dotIdx + 1] >= 'a' && lower[dotIdx + 1] <= 'z');
                    if (prevAlpha && nextAlpha)
                        return true;
                }
            }

            return false;
        }

        private bool HasHighConfidencePhraseMatch(IList<string> zyList, double minPhraseScore)
        {
            int n = zyList.Count;
            if (n < 2) return false;
            var keySb = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                keySb.Clear();
                keySb.Append(zyList[i]);
                int maxLen = Math.Min(4, n - i);
                for (int len = 2; len <= maxLen; len++)
                {
                    keySb.Append('|');
                    keySb.Append(zyList[i + len - 1]);
                    Tuple<string, double> entry;
                    if (_phraseDict.TryGetValue(keySb.ToString(), out entry) && entry.Item2 >= minPhraseScore)
                        return true;
                }
            }
            return false;
        }

        private static bool IsAllCodeOrBulletPunctuation(IList<ZhuyinSyllable> syls)
        {
            if (syls == null || syls.Count == 0) return false;
            for (int i = 0; i < syls.Count; i++)
            {
                string raw = syls[i].RawKeys;
                if (raw.Length != 3 || raw[2] != ' ')
                    return false;
                char p = raw[1];
                if (p != ';' && p != '.' && p != ',')
                    return false;
            }
            return true;
        }

        private ZhuyinSyllable TryExtractTrailingStrongFirstToneSyllable()
        {
            if (_tokenHasForbiddenChar) return null;
            string hist = _tokenHistory.ToString();
            if (hist.Length < 5 || hist[hist.Length - 1] != ' ') return null;
            if (LooksLikeUrlOrPathOrCode(hist) || hist.IndexOf('/') >= 0) return null;
            for (int i = 1; i < hist.Length - 1; i++)
            {
                if (hist[i] == '.' && char.IsLetter(hist[i - 1]) && char.IsLetter(hist[i + 1]))
                    return null;
            }

            // Look for a 3-key + Space (=4 chars) strong letter+digit 1st-tone syllable at the end (e.g. "2jo ", "tj0 ", "5j0 ")
            int start = hist.Length - 4;
            if (start <= 0) return null;
            // Don't split right in the middle of a multi-digit number (e.g. "2026a0 ")
            if (char.IsDigit(hist[start - 1])) return null;

            string sub = hist.Substring(start); // length 4, ends with ' '
            string trimmed = sub.Trim();
            if (ExcludedMixedTokens.Contains(trimmed)) return null;

            bool hasDigit = false, hasLetter = false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c >= '0' && c <= '9') hasDigit = true;
                else if (c >= 'a' && c <= 'z') hasLetter = true;
            }
            if (!hasDigit || !hasLetter) return null;

            List<string> syls;
            if (TryParseFullZhuyin(sub, false, out syls) && syls.Count == 1)
            {
                return new ZhuyinSyllable
                {
                    RawKeys = sub,
                    Zhuyin = syls[0],
                    HasNonAlphaKey = true,
                    IsFirstToneSpace = true
                };
            }
            return null;
        }

        private DetectionResult TryRecoverSuffixFromInvalidToken()
        {
            if (_tokenHasForbiddenChar) return null;

            string hist = _tokenHistory.ToString();
            if (hist.Length < Math.Max(6, MinTriggerChars)) return null;

            // Never recover inside URLs, emails, paths, domains, or code assignments
            if (LooksLikeUrlOrPathOrCode(hist))
                return null;

            // Inside an invalid token, '/' or letter+'.'+letter almost certainly indicates a URL/path/domain/filename
            if (hist.IndexOf('/') >= 0)
                return null;
            for (int i = 1; i < hist.Length - 1; i++)
            {
                if (hist[i] == '.' && char.IsLetter(hist[i - 1]) && char.IsLetter(hist[i + 1]))
                    return null;
            }

            // Try suffix start positions so the longest valid complete Zhuyin suffix (>=2 syllables, >=2 non-alpha keys) wins
            int minLen = Math.Max(6, MinTriggerChars);
            int maxStart = hist.Length - minLen;
            for (int start = 1; start <= maxStart; start++)
            {
                string sub = hist.Substring(start);
                if (!ContainsAsciiLetter(sub))
                    continue;
                if (_sessionIgnoredRaws.Contains(sub.Trim()))
                    continue;

                List<string> syls;
                if (TryParseFullZhuyin(sub, false, out syls) && syls.Count >= 2)
                {
                    int nonAlphaCount = 0;
                    for (int k = 0; k < sub.Length; k++)
                        if (!char.IsLetter(sub[k]) && sub[k] != ' ') nonAlphaCount++;
                    if (nonAlphaCount >= 2)
                    {
                        string zh = DecodeSyllables(syls);
                        return new DetectionResult
                        {
                            ShouldTrigger = true,
                            CompletedRawText = sub,
                            PendingPartialRaw = "",
                            RawText = sub,
                            ChineseText = zh,
                            Syllables = new List<ZhuyinSyllable>(),
                            ZhuyinDisplay = string.Join(" ", syls.ToArray())
                        };
                    }
                }
            }
            return null;
        }

        private DetectionResult EvaluateOnPartial(bool allowTrigger)
        {
            string body = BuildCurrentBody();
            if (!IsValidBodyPrefix(body))
            {
                _completedSyllables.Clear();
                ClearCurrentSyllable();
                _inInvalidToken = true;
                return null;
            }
            return allowTrigger ? EvaluateTrigger() : null;
        }

        private string BuildCurrentBody()
        {
            var sb = new StringBuilder(3);
            if (_curInitial != '\0') sb.Append(_curInitial);
            if (_curMedial != '\0') sb.Append(_curMedial);
            if (_curRime != '\0') sb.Append(_curRime);
            return sb.ToString();
        }

        private DetectionResult EvaluateTrigger()
        {
            int completedCount = _completedSyllables.Count;
            if (completedCount < 1)
                return null;

            int completedRawChars = 0;
            bool anyStrongIndicator = _curHasNonAlpha;
            bool allCommonEnglish = true;
            bool hasAnyAsciiLetter = false;
            int maxTrimmedSylLen = 0;

            var completedSb = new StringBuilder();
            var zyList = new List<string>(completedCount);

            for (int i = 0; i < completedCount; i++)
            {
                var s = _completedSyllables[i];
                completedRawChars += s.RawKeys.Length;
                completedSb.Append(s.RawKeys);
                zyList.Add(s.Zhuyin);

                if (s.HasNonAlphaKey)
                    anyStrongIndicator = true;

                string trimmed = s.RawKeys.Trim();
                if (trimmed.Length > maxTrimmedSylLen)
                    maxTrimmedSylLen = trimmed.Length;
                if (!CommonEnglishWords.Contains(trimmed))
                    allCommonEnglish = false;
                if (!hasAnyAsciiLetter && ContainsAsciiLetter(s.RawKeys))
                    hasAnyAsciiLetter = true;
            }

            string completedRaw = completedSb.ToString();
            string pendingPartial = _currentRaw.ToString();
            string fullRaw = completedRaw + pendingPartial;

            // Session undo whitelist: never re-trigger on a recently undone false positive
            if (_sessionIgnoredRaws.Contains(fullRaw.Trim()) || _sessionIgnoredRaws.Contains(completedRaw.Trim()))
                return null;

            // Hard Reject 1: Zero ASCII letters (pure digits / fractions / decimals / numeric code)
            // Exception: >=2 syllables containing a Daqian non-digit symbol ('/', ';', ',', '.', '-')
            // that matches a high-frequency real Chinese phrase (e.g. "2/32/3" -> 等等)!
            if (!hasAnyAsciiLetter)
            {
                bool hasDaqianSymbol = false;
                for (int k = 0; k < completedRaw.Length; k++)
                {
                    char c = completedRaw[k];
                    if (c == '/' || c == ';' || c == ',' || c == '.' || c == '-')
                    {
                        hasDaqianSymbol = true;
                        break;
                    }
                }
                bool allowSymbolPhrase = completedCount >= 2 &&
                                         hasDaqianSymbol &&
                                         !IsAllCodeOrBulletPunctuation(_completedSyllables) &&
                                         HasHighConfidencePhraseMatch(zyList, 4.0);
                if (!allowSymbolPhrase)
                    return null;
            }

            // Hard Reject 2: Code semicolons or English list markers (e.g. "a; b; ", "c; d; ", "a. b. ")
            // Allow genuine high-frequency Chinese phrases like "e; e; " (剛剛, score 9.0) that hit _phraseDict!
            if (IsAllCodeOrBulletPunctuation(_completedSyllables) && !HasHighConfidencePhraseMatch(zyList, 5.0))
                return null;

            int partialChars = _currentRaw.Length;
            int totalRawChars = completedRawChars + partialChars;

            // Mode 0: Instant Single-Syllable Mixed Mode (e.g. u.3 -> 有, tj0  -> 穿, h94 -> 蔡, su3 -> 你, fu06 -> 前)
            if (MinTriggerChars <= 0)
            {
                bool shouldFire = false;
                if (completedCount == 1 && partialChars == 0)
                {
                    string raw = _completedSyllables[0].RawKeys;
                    string trimmed = raw.Trim();
                    // Check: >= 3 real non-space keys (e.g. "u.3", "tj0 ", "su3", "2jo ") AND mixes letter + digit.
                    // 2-key+Space codes like "s8 ", "h8 ", "a8 ", "7g " wait for a 2nd syllable so Excel/chess/series codes never false-trigger!
                    if (trimmed.Length >= 3 && !ExcludedMixedTokens.Contains(trimmed))
                    {
                        bool hasDigit = false;
                        bool hasAsciiLetter = false;
                        for (int k = 0; k < trimmed.Length; k++)
                        {
                            char c = trimmed[k];
                            if (c >= '0' && c <= '9') hasDigit = true;
                            else if (c >= 'a' && c <= 'z') hasAsciiLetter = true;
                        }
                        if (hasDigit && hasAsciiLetter)
                            shouldFire = true;
                    }
                }
                else if (completedCount >= 2 && partialChars == 0)
                {
                    if (!anyStrongIndicator)
                    {
                        // Pure-alpha 1st-tone sequence (e.g. "gj tj " -> 輸出 vs "ai ui " -> 摸喲):
                        // Never trigger on ALL-CAPS (CapsLock) pure-letter acronyms like "API", "TODO", "AI UI"!
                        // Inside English momentum (>=2 English words), require ultra-high phrase score (>=6.0, e.g. "gj tj " 輸出 8.80).
                        double minScore = _consecutiveEnglishWords >= 2 ? 6.0 : 4.2;
                        if (!_hasCapsLockChar &&
                            !allCommonEnglish &&
                            totalRawChars >= 6 &&
                            HasHighConfidencePhraseMatch(zyList, minScore))
                        {
                            shouldFire = true;
                        }
                    }
                    else if (totalRawChars >= 4)
                    {
                        // Strong multi-syllable (e.g. "u 284" -> 一大, "u/ jp6" -> 英文, "nj ap6" -> 蘇們)
                        // Guard against short 2+2 alphanumeric leetspeak/ID tokens (e.g. "g4m3", "h4ck ", "t4sk "):
                        // if every syllable is <=2 non-space chars, require a real dictionary phrase match!
                        if (maxTrimmedSylLen >= 3 || HasHighConfidencePhraseMatch(zyList, 3.5))
                            shouldFire = true;
                    }
                }

                if (!shouldFire)
                    return null;
            }
            else
            {
                // Character-count mode (6 or 8 chars including spaces)
                if (totalRawChars < MinTriggerChars)
                    return null;

                if (!anyStrongIndicator)
                {
                    if (_hasCapsLockChar)
                        return null;
                    if (completedCount < 2)
                        return null;
                    if (allCommonEnglish)
                        return null;
                    if (_consecutiveEnglishWords >= 2)
                        return null;
                    if (totalRawChars < Math.Max(7, MinTriggerChars))
                        return null;
                    if (!HasHighConfidencePhraseMatch(zyList, 4.2))
                        return null;
                }
                else
                {
                    if (completedCount == 1)
                    {
                        if (!_completedSyllables[0].HasNonAlphaKey)
                            return null;
                        if (partialChars < 2)
                            return null;
                    }
                    else if (completedCount == 2 && maxTrimmedSylLen <= 2 && !HasHighConfidencePhraseMatch(zyList, 3.5))
                    {
                        return null;
                    }
                }
            }

            // Build result!
            var syls = new List<ZhuyinSyllable>(_completedSyllables);
            string chinese = DecodeSyllables(zyList);

            return new DetectionResult
            {
                ShouldTrigger = true,
                CompletedRawText = completedRaw,
                PendingPartialRaw = pendingPartial,
                RawText = fullRaw,
                ChineseText = chinese,
                Syllables = syls,
                ZhuyinDisplay = string.Join(" ", zyList.ToArray())
            };
        }

        /// <summary>
        /// Dynamic-programming (Viterbi) decoder: converts a list of Zhuyin syllables
        /// into the highest-scoring Traditional Chinese character/phrase sequence.
        /// </summary>
        public string DecodeSyllables(IList<string> syllables)
        {
            int n = syllables.Count;
            if (n == 0) return "";

            double[] dp = new double[n + 1];
            int[] prevIdx = new int[n + 1];
            string[] chosen = new string[n + 1];

            for (int i = 1; i <= n; i++)
                dp[i] = double.NegativeInfinity;
            dp[0] = 0.0;

            for (int i = 0; i < n; i++)
            {
                if (double.IsNegativeInfinity(dp[i])) continue;

                int maxLen = Math.Min(4, n - i);
                var keySb = new StringBuilder();
                for (int len = 1; len <= maxLen; len++)
                {
                    if (len > 1) keySb.Append('|');
                    keySb.Append(syllables[i + len - 1]);
                    string key = keySb.ToString();

                    Tuple<string, double> entry;
                    if (len == 1)
                    {
                        if (_singleDict.TryGetValue(key, out entry))
                        {
                            double cand = dp[i] + entry.Item2;
                            if (cand > dp[i + 1])
                            {
                                dp[i + 1] = cand;
                                prevIdx[i + 1] = i;
                                chosen[i + 1] = entry.Item1;
                            }
                        }
                        else
                        {
                            double cand = dp[i] - 5.0;
                            if (cand > dp[i + 1])
                            {
                                dp[i + 1] = cand;
                                prevIdx[i + 1] = i;
                                chosen[i + 1] = key;
                            }
                        }
                    }
                    else
                    {
                        if (_phraseDict.TryGetValue(key, out entry))
                        {
                            double phraseScore = entry.Item2 * len + (len - 1) * 4.5;
                            double cand = dp[i] + phraseScore;
                            if (cand > dp[i + len])
                            {
                                dp[i + len] = cand;
                                prevIdx[i + len] = i;
                                chosen[i + len] = entry.Item1;
                            }
                        }
                    }
                }
            }

            var parts = new List<string>();
            int cur = n;
            while (cur > 0)
            {
                parts.Add(chosen[cur]);
                cur = prevIdx[cur];
            }
            parts.Reverse();
            return string.Concat(parts.ToArray());
        }

        public bool TryConvertString(string input, out string chineseOutput, out string zhuyinDisplay)
        {
            chineseOutput = input;
            zhuyinDisplay = "";
            if (string.IsNullOrEmpty(input))
                return false;

            string trimmedInput = input.Trim();
            // Never convert pure URLs, emails, paths, code expressions, or pure numbers
            if (LooksLikeUrlOrPathOrCode(trimmedInput) || !ContainsAsciiLetter(trimmedInput))
                return false;

            bool hadUpperInput = false;
            for (int k = 0; k < input.Length; k++)
            {
                if (input[k] >= 'A' && input[k] <= 'Z') { hadUpperInput = true; break; }
            }
            string parseInput = hadUpperInput ? input.ToLowerInvariant() : input;
            string trimmedLower = parseInput.Trim();

            List<string> fullSyls;
            if (TryParseFullZhuyin(parseInput, true, out fullSyls) && fullSyls.Count >= 1)
            {
                // If entire string is pure letters + spaces (no strong indicator), require a known Chinese phrase (and reject ALL-CAPS English)
                bool hasStrongFull = false;
                for (int k = 0; k < trimmedLower.Length; k++)
                {
                    char c = trimmedLower[k];
                    if (!char.IsLetter(c) && c != ' ') { hasStrongFull = true; break; }
                }
                if (!hasStrongFull && (hadUpperInput || !HasHighConfidencePhraseMatch(fullSyls, 4.2)))
                    return false;

                chineseOutput = DecodeSyllables(fullSyls);
                zhuyinDisplay = string.Join(" ", fullSyls.ToArray());
                return true;
            }

            var outSb = new StringBuilder();
            var zyAll = new List<string>();
            bool convertedAny = false;
            int idx = 0;
            while (idx < input.Length)
            {
                if (idx == 0 || char.IsWhiteSpace(input[idx - 1]))
                {
                    // Extract current whitespace-delimited token to guard URLs/emails/paths
                    int tokEnd = idx;
                    while (tokEnd < input.Length && !char.IsWhiteSpace(input[tokEnd]))
                        tokEnd++;
                    string curTok = input.Substring(idx, tokEnd - idx);
                    if (LooksLikeUrlOrPathOrCode(curTok))
                    {
                        outSb.Append(curTok);
                        idx = tokEnd;
                        continue;
                    }

                    int consumed;
                    List<string> runSyls;
                    bool hasStrong;
                    if (TryParsePrefixRun(parseInput, idx, out consumed, out runSyls, out hasStrong))
                    {
                        string seg = input.Substring(idx, consumed);
                        bool segHadUpper = false;
                        for (int k = 0; k < seg.Length; k++)
                            if (seg[k] >= 'A' && seg[k] <= 'Z') { segHadUpper = true; break; }
                        bool endOk = (idx + consumed == input.Length) || char.IsWhiteSpace(input[idx + consumed]) ||
                                     (consumed > 0 && input[idx + consumed - 1] == ' ');
                        bool validSeg = endOk && ContainsAsciiLetter(seg) && !LooksLikeUrlOrPathOrCode(seg) &&
                                        ((hasStrong && runSyls.Count >= 2) ||
                                         (!segHadUpper && runSyls.Count >= 3 && HasHighConfidencePhraseMatch(runSyls, 4.2)));
                        if (validSeg)
                        {
                            outSb.Append(DecodeSyllables(runSyls));
                            zyAll.AddRange(runSyls);
                            convertedAny = true;
                            idx += consumed;
                            continue;
                        }
                    }
                }
                outSb.Append(input[idx]);
                idx++;
            }

            if (convertedAny)
            {
                chineseOutput = outSb.ToString();
                zhuyinDisplay = string.Join(" ", zyAll.ToArray());
                return true;
            }

            return false;
        }

        private bool TryParseFullZhuyin(string input, bool allowTrailingImplicitFirstTone, out List<string> syllables)
        {
            syllables = new List<string>();
            int i = 0;
            int n = input.Length;
            while (i < n)
            {
                char init = '\0', med = '\0', rime = '\0';
                bool leadingNeutral = false;

                if (input[i] == '7')
                {
                    leadingNeutral = true;
                    i++;
                }

                if (i < n && InitialMap.ContainsKey(input[i]))
                {
                    init = InitialMap[input[i]];
                    i++;
                }
                if (i < n && MedialMap.ContainsKey(input[i]))
                {
                    med = MedialMap[input[i]];
                    i++;
                }
                if (i < n && RimeMap.ContainsKey(input[i]))
                {
                    rime = RimeMap[input[i]];
                    i++;
                }

                if (init == '\0' && med == '\0' && rime == '\0')
                    return false;

                string body = BuildBody(init, med, rime);
                string tone;

                if (i < n && ToneMap.ContainsKey(input[i]))
                {
                    char tc = input[i];
                    if (leadingNeutral && tc != ' ')
                        return false;
                    tone = leadingNeutral ? "˙" : ToneMap[tc];
                    i++;
                }
                else if (i == n && allowTrailingImplicitFirstTone)
                {
                    tone = leadingNeutral ? "˙" : "";
                }
                else
                {
                    return false;
                }

                string full = body + tone;
                if (!IsValidSyllable(full))
                    return false;
                syllables.Add(full);
            }
            return syllables.Count > 0;
        }

        private bool TryParsePrefixRun(string input, int start, out int consumed, out List<string> syllables, out bool hasStrong)
        {
            syllables = new List<string>();
            consumed = 0;
            hasStrong = false;

            int i = start;
            int n = input.Length;
            while (i < n)
            {
                char init = '\0', med = '\0', rime = '\0';
                bool leadingNeutral = false;
                bool sylStrong = false;

                if (input[i] == '7')
                {
                    leadingNeutral = true;
                    sylStrong = true;
                    i++;
                }
                if (i < n && InitialMap.ContainsKey(input[i]))
                {
                    if (!char.IsLetter(input[i])) sylStrong = true;
                    init = InitialMap[input[i]];
                    i++;
                }
                if (i < n && MedialMap.ContainsKey(input[i]))
                {
                    if (!char.IsLetter(input[i])) sylStrong = true;
                    med = MedialMap[input[i]];
                    i++;
                }
                if (i < n && RimeMap.ContainsKey(input[i]))
                {
                    if (!char.IsLetter(input[i])) sylStrong = true;
                    rime = RimeMap[input[i]];
                    i++;
                }

                if (init == '\0' && med == '\0' && rime == '\0')
                    break;

                string body = BuildBody(init, med, rime);
                string tone;

                if (i < n && ToneMap.ContainsKey(input[i]))
                {
                    char tc = input[i];
                    if (leadingNeutral && tc != ' ')
                        break;
                    if (tc != ' ') sylStrong = true;
                    tone = leadingNeutral ? "˙" : ToneMap[tc];
                    i++;
                }
                else if (i == n)
                {
                    tone = leadingNeutral ? "˙" : "";
                }
                else
                {
                    break;
                }

                string full = body + tone;
                if (!IsValidSyllable(full))
                    break;

                syllables.Add(full);
                if (sylStrong) hasStrong = true;
                consumed = i - start;
            }
            return syllables.Count > 0;
        }

        private static string BuildBody(char init, char med, char rime)
        {
            var sb = new StringBuilder(3);
            if (init != '\0') sb.Append(init);
            if (med != '\0') sb.Append(med);
            if (rime != '\0') sb.Append(rime);
            return sb.ToString();
        }
    }
}
