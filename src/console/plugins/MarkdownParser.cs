// ---------------------------------------------------------------------------
// LoomC.MarkdownParser.cs
// Pure-logic Markdown block parser. C# 5.0 compatible.
// No WinForms / System.Drawing / third-party dependencies.
// Compiles cleanly with .NET Framework 4.x csc.exe.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Text;

namespace LoomC
{
    /// <summary>Kind of a top level Markdown block.</summary>
    public enum MarkdownBlockKind
    {
        Prose,
        Code,
        Table
    }

    /// <summary>One parsed Markdown block.</summary>
    public sealed class MarkdownBlock
    {
        public MarkdownBlockKind Kind;

        /// <summary>Only used by Code blocks ("python", "ascii", "" ...).</summary>
        public string Language;

        /// <summary>
        /// Prose : original text of the paragraph (inner line breaks kept).
        /// Code  : raw lines inside the fence, fence lines excluded.
        /// Table : aligned monospaced plain text table.
        /// </summary>
        public string Content;

        public MarkdownBlock()
        {
            Kind = MarkdownBlockKind.Prose;
            Language = string.Empty;
            Content = string.Empty;
        }
    }

    /// <summary>Parses Markdown into Prose / Code / Table blocks.</summary>
    public static class MarkdownBlockParser
    {
        private const char FenceBacktick = '`';
        private const char FenceTilde = '~';
        private const int MinFenceLength = 3;

        private const char BoxVertical = '\u2502';   // │
        private const char BoxCross = '\u253C';      // ┼
        private const char BoxHorizontal = '\u2500'; // ─

        // -------------------------------------------------------------------
        // Public API
        // -------------------------------------------------------------------

        public static List<MarkdownBlock> Parse(string markdown)
        {
            List<MarkdownBlock> blocks = new List<MarkdownBlock>();
            if (markdown == null)
            {
                return blocks;
            }

            string text = NormalizeNewLines(markdown);
            string[] lines = text.Split('\n');

            List<string> prose = new List<string>();
            int i = 0;

            while (i < lines.Length)
            {
                string line = lines[i];

                string fenceChar;
                int fenceLen;
                string info;

                // ---- fenced code block -------------------------------------
                if (TryReadFence(line, out fenceChar, out fenceLen, out info))
                {
                    FlushProse(blocks, prose);

                    List<string> code = new List<string>();
                    i = i + 1;
                    while (i < lines.Length)
                    {
                        string cur = lines[i];
                        string curChar;
                        int curLen;
                        string curInfo;
                        i = i + 1;

                        if (TryReadFence(cur, out curChar, out curLen, out curInfo)
                            && curChar == fenceChar
                            && curLen >= fenceLen
                            && curInfo.Trim().Length == 0)
                        {
                            break; // closing fence consumed
                        }
                        code.Add(cur);
                    }

                    MarkdownBlock codeBlock = new MarkdownBlock();
                    codeBlock.Kind = MarkdownBlockKind.Code;
                    codeBlock.Language = info;
                    codeBlock.Content = string.Join("\n", code.ToArray());
                    blocks.Add(codeBlock);
                    continue;
                }

                // ---- table --------------------------------------------------
                if (IsTableRow(line))
                {
                    int j = i;
                    List<string> run = new List<string>();
                    while (j < lines.Length && IsTableRow(lines[j]))
                    {
                        run.Add(lines[j]);
                        j = j + 1;
                    }

                    if (run.Count >= 2 && IsSeparatorLine(run[1]))
                    {
                        FlushProse(blocks, prose);

                        MarkdownBlock tableBlock = new MarkdownBlock();
                        tableBlock.Kind = MarkdownBlockKind.Table;
                        tableBlock.Language = string.Empty;
                        tableBlock.Content = FormatAlignedTable(run);
                        blocks.Add(tableBlock);

                        i = j;
                        continue;
                    }
                    // not a real table -> fall through and treat as prose
                }

                // ---- blank line ---------------------------------------------
                if (IsBlank(line))
                {
                    FlushProse(blocks, prose);
                    i = i + 1;
                    continue;
                }

                // ---- prose line ---------------------------------------------
                prose.Add(line);
                i = i + 1;
            }

            FlushProse(blocks, prose);
            return blocks;
        }

        public static string FormatAlignedTable(List<string> rawLines)
        {
            if (rawLines == null)
            {
                return string.Empty;
            }

            List<string[]> rows = new List<string[]>();
            for (int i = 0; i < rawLines.Count; i++)
            {
                string line = rawLines[i];
                if (line == null)
                {
                    continue;
                }
                if (i == 1 && IsSeparatorLine(line))
                {
                    continue; // separator row
                }
                rows.Add(SplitRowCells(line));
            }

            if (rows.Count == 0)
            {
                return string.Empty;
            }

            int cols = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Length > cols)
                {
                    cols = rows[r].Length;
                }
            }
            if (cols == 0)
            {
                return string.Empty;
            }

            const int maxTableCols = 24;
            const int maxColWidth = 100;
            const int maxTableOutputChars = 256 * 1024;
            if (cols > maxTableCols)
            {
                cols = maxTableCols;
            }

            int[] widths = new int[cols];
            for (int r = 0; r < rows.Count; r++)
            {
                int rowCols = Math.Min(rows[r].Length, cols);
                for (int c = 0; c < rowCols; c++)
                {
                    int w = GetDisplayWidth(rows[r][c]);
                    if (w > maxColWidth) w = maxColWidth;
                    if (w > widths[c])
                    {
                        widths[c] = w;
                    }
                }
            }

            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < rows.Count; r++)
            {
                if (sb.Length > maxTableOutputChars)
                {
                    sb.Append("\n... (表格过大已截断)");
                    break;
                }
                if (r > 0)
                {
                    sb.Append("\n");
                }
                sb.Append(BuildRowLine(rows[r], widths, cols));

                if (r == 0)
                {
                    sb.Append("\n");
                    sb.Append(BuildSeparatorLine(widths, cols));
                }
            }
            return sb.ToString();
        }

        public static int GetDisplayWidth(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return 0;
            }

            int width = 0;
            for (int i = 0; i < s.Length; i++)
            {
                width = width + (IsWideChar(s[i]) ? 2 : 1);
            }
            return width;
        }

        public static string PadRightVisual(string s, int width)
        {
            string value = (s == null) ? string.Empty : s;
            int current = GetDisplayWidth(value);
            if (current >= width)
            {
                return value;
            }
            return value + new string(' ', width - current);
        }

        // -------------------------------------------------------------------
        // Internals
        // -------------------------------------------------------------------

        private static string NormalizeNewLines(string markdown)
        {
            string text = markdown.Replace("\r\n", "\n");
            text = text.Replace("\r", "\n");
            return text;
        }

        private static void FlushProse(List<MarkdownBlock> blocks, List<string> prose)
        {
            if (prose.Count == 0)
            {
                return;
            }

            int first = 0;
            int last = prose.Count - 1;
            while (first <= last && IsBlank(prose[first]))
            {
                first = first + 1;
            }
            while (last >= first && IsBlank(prose[last]))
            {
                last = last - 1;
            }

            if (first > last)
            {
                prose.Clear();
                return;
            }

            List<string> kept = new List<string>();
            for (int i = first; i <= last; i++)
            {
                kept.Add(prose[i]);
            }

            MarkdownBlock block = new MarkdownBlock();
            block.Kind = MarkdownBlockKind.Prose;
            block.Language = string.Empty;
            block.Content = string.Join("\n", kept.ToArray());
            blocks.Add(block);

            prose.Clear();
        }

        private static bool IsBlank(string line)
        {
            if (line == null)
            {
                return true;
            }
            for (int i = 0; i < line.Length; i++)
            {
                if (!char.IsWhiteSpace(line[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool TryReadFence(string line, out string fenceChar, out int fenceLen, out string info)
        {
            fenceChar = string.Empty;
            fenceLen = 0;
            info = string.Empty;

            if (line == null)
            {
                return false;
            }

            string t = line.Trim();
            if (t.Length == 0)
            {
                return false;
            }

            char c = t[0];
            if (c != FenceBacktick && c != FenceTilde)
            {
                return false;
            }

            int n = 0;
            while (n < t.Length && t[n] == c)
            {
                n = n + 1;
            }
            if (n < MinFenceLength)
            {
                return false;
            }

            fenceChar = c.ToString();
            fenceLen = n;
            info = FirstToken(t.Substring(n).Trim());
            return true;
        }

        private static string FirstToken(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            string t = s.Trim();
            for (int i = 0; i < t.Length; i++)
            {
                if (char.IsWhiteSpace(t[i]))
                {
                    return t.Substring(0, i);
                }
            }
            return t;
        }

        private static bool IsTableRow(string line)
        {
            if (line == null)
            {
                return false;
            }
            string t = line.Trim();
            if (t.Length < 2)
            {
                return false;
            }
            if (t[0] != '|')
            {
                return false;
            }
            if (t[t.Length - 1] != '|')
            {
                return false;
            }
            return true;
        }

        private static bool IsSeparatorLine(string line)
        {
            if (line == null)
            {
                return false;
            }
            string t = line.Trim();
            if (t.Length == 0)
            {
                return false;
            }

            bool hasDash = false;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (c == '|')
                {
                    continue;
                }
                if (c == ':')
                {
                    continue;
                }
                if (c == ' ' || c == '\t')
                {
                    continue;
                }
                if (c == '-')
                {
                    hasDash = true;
                    continue;
                }
                return false;
            }
            return hasDash;
        }

        private static string[] SplitRowCells(string line)
        {
            string t = (line == null) ? string.Empty : line.Trim();
            if (t.StartsWith("|"))
            {
                t = t.Substring(1);
            }
            if (t.EndsWith("|"))
            {
                t = t.Substring(0, t.Length - 1);
            }

            string[] parts = t.Split('|');
            string[] cells = new string[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                cells[i] = parts[i].Trim();
            }
            return cells;
        }

        private static string BuildRowLine(string[] cells, int[] widths, int cols)
        {
            StringBuilder sb = new StringBuilder();
            for (int c = 0; c < cols; c++)
            {
                if (c > 0)
                {
                    sb.Append(BoxVertical);
                }
                sb.Append(" ");
                string cell = (c < cells.Length) ? cells[c] : string.Empty;
                sb.Append(PadRightVisual(cell, widths[c]));
                sb.Append(" ");
            }
            return sb.ToString();
        }

        private static string BuildSeparatorLine(int[] widths, int cols)
        {
            StringBuilder sb = new StringBuilder();
            for (int c = 0; c < cols; c++)
            {
                if (c > 0)
                {
                    sb.Append(BoxCross);
                }
                sb.Append(new string(BoxHorizontal, widths[c] + 2));
            }
            return sb.ToString();
        }

        private static bool IsWideChar(char c)
        {
            int v = c;
            if (v >= 0x1100 && v <= 0x115F) return true;   // Hangul Jamo
            if (v >= 0x2E80 && v <= 0xA4CF) return true;   // CJK radicals .. Yi
            if (v >= 0xAC00 && v <= 0xD7A3) return true;   // Hangul syllables
            if (v >= 0xF900 && v <= 0xFAFF) return true;   // CJK compat ideographs
            if (v >= 0xFE10 && v <= 0xFE6F) return true;   // vertical forms / fullwidth punct
            if (v >= 0xFF00 && v <= 0xFF60) return true;   // fullwidth ASCII
            if (v >= 0xFFE0 && v <= 0xFFE6) return true;   // fullwidth signs
            return false;
        }
    }
}