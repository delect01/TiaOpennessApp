using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TiaOpennessApp.Models.Catalog;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Tag templates as a text file, one tag per line (';' separated, '#' = comment line):
    /// <c>TypeKey;Name;IoType;Offset;DataType;TagTable;Comment</c>. Offset is "byte" or "byte.bit";
    /// TagTable may be empty (= device name). A first line starting with "TypeKey" is a header.
    /// </summary>
    public static class TagTemplateCsv
    {
        public static readonly string[] Columns = { "TypeKey", "Name", "IoType", "Offset", "DataType", "TagTable", "Comment" };

        public static List<TagTemplate> Read(string path, List<string> errors)
        {
            var templates = new List<TagTemplate>();
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    continue;
                string[] f = line.Split(';').Select(s => s.Trim()).ToArray();
                if (f[0].Equals("TypeKey", StringComparison.OrdinalIgnoreCase))
                    continue;
                string where = $"{Path.GetFileName(path)} line {i + 1}";
                if (f.Length < 5)
                {
                    errors.Add($"{where}: needs at least TypeKey;Name;IoType;Offset;DataType.");
                    continue;
                }
                if (!TagTemplateExpander.TryParseOffset(f[3], out int byteOffset, out int bitOffset))
                {
                    errors.Add($"{where}: offset '{f[3]}' is not 'byte' or 'byte.bit'.");
                    continue;
                }
                templates.Add(new TagTemplate
                {
                    TypeKey = f[0],
                    Name = f[1],
                    IoType = f[2].ToUpperInvariant() == "E" ? "I" : f[2].ToUpperInvariant() == "A" ? "Q" : f[2].ToUpperInvariant(),
                    ByteOffset = byteOffset,
                    BitOffset = bitOffset,
                    DataType = f[4],
                    TagTable = f.Length > 5 ? f[5] : string.Empty,
                    Comment = f.Length > 6 ? string.Join(";", f.Skip(6)) : string.Empty,
                });
            }
            return templates;
        }

        public static void Write(string path, IEnumerable<TagTemplate> templates)
        {
            var text = new StringBuilder();
            text.AppendLine(string.Join(";", Columns));
            foreach (TagTemplate t in templates)
                text.AppendLine(string.Join(";", t.TypeKey, t.Name, t.IoType,
                    t.BitOffset == 0 ? t.ByteOffset.ToString(CultureInfo.InvariantCulture) : $"{t.ByteOffset}.{t.BitOffset}",
                    t.DataType, t.TagTable, t.Comment));
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(true));
        }
    }
}
