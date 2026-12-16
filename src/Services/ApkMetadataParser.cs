using System;
using System.Collections.Generic;
using System.Text;

namespace H_ADB.Services;

public sealed record ManifestIconInfo(string? LabelRaw, uint? LabelResId, uint? IconResId, uint? RoundIconResId);
public sealed record AdaptiveIconRefs(uint? BackgroundResId, uint? ForegroundResId, uint? BackgroundColor, uint? ForegroundColor);
public sealed record ResourceCandidate(string Value, ushort Density, string Language);

/// <summary>
/// Zero-dependency binary AndroidManifest.xml (AXML) and resources.arsc (ARSC) parser.
/// </summary>
public static class ApkMetadataParser
{
    private const ushort RES_STRING_POOL_TYPE = 0x0001;
    private const ushort RES_TABLE_TYPE = 0x0002;
    private const ushort RES_XML_TYPE = 0x0003;
    private const ushort RES_XML_RESOURCE_MAP_TYPE = 0x0180;
    private const ushort RES_XML_START_ELEMENT_TYPE = 0x0102;
    private const ushort RES_TABLE_PACKAGE_TYPE = 0x0200;
    private const ushort RES_TABLE_TYPE_TYPE = 0x0201;

    private const uint ATTR_LABEL = 0x01010001;
    private const uint ATTR_ICON = 0x01010002;
    private const uint ATTR_ROUND_ICON = 0x0101052c;
    private const uint ATTR_DRAWABLE = 0x01010199;

    private const byte TYPE_REFERENCE = 0x01;
    private const byte TYPE_STRING = 0x03;
    private const byte TYPE_INT_COLOR_ARGB8 = 0x1c;
    private const byte TYPE_INT_COLOR_RGB8 = 0x1d;
    private const byte TYPE_INT_COLOR_ARGB4 = 0x1e;
    private const byte TYPE_INT_COLOR_RGB4 = 0x1f;

    public static ManifestIconInfo ParseManifest(byte[] axml)
    {
        if (axml.Length < 8 || ReadU16(axml, 0) != RES_XML_TYPE)
            return new ManifestIconInfo(null, null, null, null);

        string[] strings = Array.Empty<string>();
        uint[] resourceMap = Array.Empty<uint>();

        string? appLabelRaw = null;
        uint? appLabelRes = null;
        uint? appIconRes = null;
        uint? appRoundIconRes = null;

        int pos = ReadU16(axml, 2);
        while (pos + 8 <= axml.Length)
        {
            ushort type = ReadU16(axml, pos);
            ushort headerSize = ReadU16(axml, pos + 2);
            int chunkSize = (int)ReadU32(axml, pos + 4);
            if (chunkSize < 8 || pos + chunkSize > axml.Length) break;

            if (type == RES_STRING_POOL_TYPE)
            {
                strings = ReadStringPool(axml, pos, chunkSize);
            }
            else if (type == RES_XML_RESOURCE_MAP_TYPE)
            {
                int count = Math.Max(0, (chunkSize - headerSize) / 4);
                resourceMap = new uint[count];
                for (int i = 0; i < count; i++)
                    resourceMap[i] = ReadU32(axml, pos + headerSize + i * 4);
            }
            else if (type == RES_XML_START_ELEMENT_TYPE && pos + 36 <= axml.Length)
            {
                int nameIdx = (int)ReadU32(axml, pos + 20);
                string elemName = GetString(strings, nameIdx);
                ushort attrStart = ReadU16(axml, pos + 24);
                ushort attrSize = ReadU16(axml, pos + 26);
                ushort attrCount = ReadU16(axml, pos + 28);

                if (elemName == "application" && attrSize >= 20)
                {
                    int attrOffset = pos + 16 + attrStart;
                    for (int a = 0; a < attrCount && attrOffset + 20 <= pos + chunkSize; a++, attrOffset += attrSize)
                    {
                        int attrNameIdx = (int)ReadU32(axml, attrOffset + 4);
                        int rawValueIdx = (int)ReadU32(axml, attrOffset + 8);
                        byte dataType = axml[attrOffset + 15];
                        uint data = ReadU32(axml, attrOffset + 16);

                        uint resId = (attrNameIdx >= 0 && attrNameIdx < resourceMap.Length) ? resourceMap[attrNameIdx] : 0;
                        string attrName = GetString(strings, attrNameIdx);

                        if (resId == ATTR_LABEL || attrName == "label")
                        {
                            if (dataType == TYPE_REFERENCE && data != 0) appLabelRes = data;
                            else if (dataType == TYPE_STRING) appLabelRaw = GetString(strings, (int)data);
                            else if (rawValueIdx >= 0) appLabelRaw = GetString(strings, rawValueIdx);
                        }
                        else if (resId == ATTR_ICON || attrName == "icon")
                        {
                            if (dataType == TYPE_REFERENCE && data != 0) appIconRes = data;
                        }
                        else if (resId == ATTR_ROUND_ICON || attrName == "roundIcon")
                        {
                            if (dataType == TYPE_REFERENCE && data != 0) appRoundIconRes = data;
                        }
                    }
                    break;
                }
            }
            pos += chunkSize;
        }

        return new ManifestIconInfo(appLabelRaw, appLabelRes, appIconRes, appRoundIconRes);
    }

    public static AdaptiveIconRefs ParseAdaptiveIconXml(byte[] axml)
    {
        if (axml.Length < 8 || ReadU16(axml, 0) != RES_XML_TYPE)
            return new AdaptiveIconRefs(null, null, null, null);

        string[] strings = Array.Empty<string>();
        uint[] resourceMap = Array.Empty<uint>();
        uint? bgRes = null, fgRes = null, bgColor = null, fgColor = null;

        int pos = ReadU16(axml, 2);
        while (pos + 8 <= axml.Length)
        {
            ushort type = ReadU16(axml, pos);
            ushort headerSize = ReadU16(axml, pos + 2);
            int chunkSize = (int)ReadU32(axml, pos + 4);
            if (chunkSize < 8 || pos + chunkSize > axml.Length) break;

            if (type == RES_STRING_POOL_TYPE)
            {
                strings = ReadStringPool(axml, pos, chunkSize);
            }
            else if (type == RES_XML_RESOURCE_MAP_TYPE)
            {
                int count = Math.Max(0, (chunkSize - headerSize) / 4);
                resourceMap = new uint[count];
                for (int i = 0; i < count; i++)
                    resourceMap[i] = ReadU32(axml, pos + headerSize + i * 4);
            }
            else if (type == RES_XML_START_ELEMENT_TYPE && pos + 36 <= axml.Length)
            {
                string elemName = GetString(strings, (int)ReadU32(axml, pos + 20));
                if (elemName is "background" or "foreground")
                {
                    ushort attrStart = ReadU16(axml, pos + 24);
                    ushort attrSize = ReadU16(axml, pos + 26);
                    ushort attrCount = ReadU16(axml, pos + 28);
                    int attrOffset = pos + 16 + attrStart;

                    for (int a = 0; a < attrCount && attrOffset + 20 <= pos + chunkSize; a++, attrOffset += attrSize)
                    {
                        int attrNameIdx = (int)ReadU32(axml, attrOffset + 4);
                        byte dataType = axml[attrOffset + 15];
                        uint data = ReadU32(axml, attrOffset + 16);
                        uint resId = (attrNameIdx >= 0 && attrNameIdx < resourceMap.Length) ? resourceMap[attrNameIdx] : 0;
                        string attrName = GetString(strings, attrNameIdx);

                        if (resId == ATTR_DRAWABLE || attrName == "drawable")
                        {
                            if (dataType == TYPE_REFERENCE && data != 0)
                            {
                                if (elemName == "background") bgRes ??= data;
                                else fgRes ??= data;
                            }
                            else if (dataType is TYPE_INT_COLOR_ARGB8 or TYPE_INT_COLOR_RGB8 or TYPE_INT_COLOR_ARGB4 or TYPE_INT_COLOR_RGB4)
                            {
                                uint col = NormalizeColor(dataType, data);
                                if (elemName == "background") bgColor ??= col;
                                else fgColor ??= col;
                            }
                        }
                    }
                }
            }
            pos += chunkSize;
        }
        return new AdaptiveIconRefs(bgRes, fgRes, bgColor, fgColor);
    }

    public static Dictionary<uint, List<ResourceCandidate>> ResolveResources(byte[] arsc, IEnumerable<uint> resourceIds)
    {
        var targets = new HashSet<uint>(resourceIds);
        var result = new Dictionary<uint, List<ResourceCandidate>>();
        var colorRefs = new Dictionary<uint, List<uint>>();
        if (arsc.Length < 12 || ReadU16(arsc, 0) != RES_TABLE_TYPE) return result;

        ScanArscOnce(arsc, targets, result, colorRefs);
        return result;
    }

    public static bool TryResolveColor(byte[] arsc, uint resId, out uint argb)
    {
        argb = 0;
        var targets = new HashSet<uint> { resId };
        var result = new Dictionary<uint, List<ResourceCandidate>>();
        var colors = new Dictionary<uint, List<uint>>();
        ScanArscOnce(arsc, targets, result, colors);
        if (colors.TryGetValue(resId, out var list) && list.Count > 0)
        {
            argb = list[0];
            return true;
        }
        return false;
    }

    private static void ScanArscOnce(
        byte[] arsc,
        HashSet<uint> targetIds,
        Dictionary<uint, List<ResourceCandidate>> strOut,
        Dictionary<uint, List<uint>> colorOut)
    {
        if (arsc.Length < 12 || ReadU16(arsc, 0) != RES_TABLE_TYPE || targetIds.Count == 0) return;

        int headerSize = ReadU16(arsc, 2);
        int totalSize = (int)ReadU32(arsc, 4);
        int limit = Math.Min(arsc.Length, totalSize);

        string[] globalStrings = Array.Empty<string>();
        int pos = headerSize;

        while (pos + 8 <= limit)
        {
            ushort type = ReadU16(arsc, pos);
            int chunkSize = (int)ReadU32(arsc, pos + 4);
            if (chunkSize < 8 || pos + chunkSize > limit) break;

            if (type == RES_STRING_POOL_TYPE)
            {
                globalStrings = ReadStringPool(arsc, pos, chunkSize);
            }
            else if (type == RES_TABLE_PACKAGE_TYPE && pos + 288 <= limit)
            {
                uint pkgId = ReadU32(arsc, pos + 8);
                int pkgHeader = ReadU16(arsc, pos + 2);
                int subPos = pos + pkgHeader;
                int pkgEnd = pos + chunkSize;

                while (subPos + 8 <= pkgEnd)
                {
                    ushort subType = ReadU16(arsc, subPos);
                    ushort subHeader = ReadU16(arsc, subPos + 2);
                    int subSize = (int)ReadU32(arsc, subPos + 4);
                    if (subSize < 8 || subPos + subSize > pkgEnd) break;

                    if (subType == RES_TABLE_TYPE_TYPE && subPos + 36 <= pkgEnd)
                    {
                        byte typeId = arsc[subPos + 8];
                        uint entryCount = ReadU32(arsc, subPos + 12);
                        uint entriesStart = ReadU32(arsc, subPos + 16);

                        // Extract density & language from ResTable_config (starts at subPos + 20)
                        ushort density = 0;
                        string lang = string.Empty;
                        int cfgSize = (int)ReadU32(arsc, subPos + 20);
                        if (cfgSize >= 16 && subPos + 20 + 16 <= pkgEnd)
                        {
                            char c0 = (char)arsc[subPos + 28];
                            char c1 = (char)arsc[subPos + 29];
                            if (c0 is >= 'a' and <= 'z' && c1 is >= 'a' and <= 'z')
                                lang = new string(new[] { c0, c1 });
                            density = ReadU16(arsc, subPos + 34);
                        }

                        int offsetsBase = subPos + subHeader;
                        int entriesBase = subPos + (int)entriesStart;

                        for (uint entryIdx = 0; entryIdx < entryCount; entryIdx++)
                        {
                            uint resId = (pkgId << 24) | ((uint)typeId << 16) | entryIdx;
                            if (!targetIds.Contains(resId)) continue;

                            int offPos = offsetsBase + (int)entryIdx * 4;
                            if (offPos + 4 > subPos + subSize) continue;
                            uint relOffset = ReadU32(arsc, offPos);
                            if (relOffset == 0xFFFFFFFF) continue;

                            int entryPos = entriesBase + (int)relOffset;
                            if (entryPos + 16 > subPos + subSize) continue;

                            if (TryReadEntryValue(arsc, entryPos, out byte valType, out uint valData))
                            {
                                if (valType == TYPE_STRING)
                                {
                                    string str = GetString(globalStrings, (int)valData);
                                    if (!string.IsNullOrEmpty(str))
                                    {
                                        if (!strOut.TryGetValue(resId, out var list))
                                        {
                                            list = new List<ResourceCandidate>();
                                            strOut[resId] = list;
                                        }
                                        list.Add(new ResourceCandidate(str, density, lang));
                                    }
                                }
                                else if (valType is TYPE_INT_COLOR_ARGB8 or TYPE_INT_COLOR_RGB8 or TYPE_INT_COLOR_ARGB4 or TYPE_INT_COLOR_RGB4)
                                {
                                    if (!colorOut.TryGetValue(resId, out var clist))
                                    {
                                        clist = new List<uint>();
                                        colorOut[resId] = clist;
                                    }
                                    clist.Add(NormalizeColor(valType, valData));
                                }
                            }
                        }
                    }
                    subPos += subSize;
                }
            }
            pos += chunkSize;
        }
    }

    private static bool TryReadEntryValue(byte[] arsc, int entryPos, out byte valueType, out uint valueData)
    {
        valueType = 0;
        valueData = 0;
        if (entryPos + 8 > arsc.Length) return false;

        ushort size = ReadU16(arsc, entryPos);
        ushort flags = ReadU16(arsc, entryPos + 2);
        bool isComplex = (flags & 0x0001) != 0;
        if (isComplex) return false;

        int valPos = entryPos + size;
        if (valPos + 8 > arsc.Length) return false;
        valueType = arsc[valPos + 3];
        valueData = ReadU32(arsc, valPos + 4);
        return true;
    }

    public static string? SelectBestIconPath(IEnumerable<ResourceCandidate> candidates)
    {
        string? best = null;
        int bestScore = int.MinValue;
        foreach (var c in candidates)
        {
            string v = c.Value;
            if (!v.StartsWith("res/", StringComparison.OrdinalIgnoreCase)) continue;
            int score = ScoreDensity(c.Density, v);
            if (v.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || v.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
                score += 500;
            else if (v.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                score += 50; // adaptive XML is also useful
            if (v.EndsWith(".9.png", StringComparison.OrdinalIgnoreCase))
                score -= 1000;
            if (score > bestScore)
            {
                bestScore = score;
                best = v;
            }
        }
        return best;
    }

    public static string? SelectBestLabel(IEnumerable<ResourceCandidate> candidates)
    {
        string? best = null;
        int bestScore = int.MinValue;
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c.Value)) continue;
            int score = 0;
            if (string.IsNullOrEmpty(c.Language)) score += 100;
            else if (c.Language == "en") score += 90;
            if (score > bestScore)
            {
                bestScore = score;
                best = c.Value;
            }
        }
        return best;
    }

    private static int ScoreDensity(ushort density, string path)
    {
        // Prefer xxhdpi / xhdpi for crisp 32-48px list icons without huge memory
        if (density is 480) return 400;
        if (density is 320) return 380;
        if (density is 640) return 350;
        if (density is 240) return 300;
        if (density is 160) return 200;
        if (path.Contains("xxhdpi", StringComparison.OrdinalIgnoreCase)) return 400;
        if (path.Contains("xhdpi", StringComparison.OrdinalIgnoreCase)) return 380;
        if (path.Contains("xxxhdpi", StringComparison.OrdinalIgnoreCase)) return 350;
        if (path.Contains("hdpi", StringComparison.OrdinalIgnoreCase)) return 300;
        if (path.Contains("mdpi", StringComparison.OrdinalIgnoreCase)) return 200;
        return 100;
    }

    private static string[] ReadStringPool(byte[] data, int chunkStart, int chunkSize)
    {
        if (chunkStart + 28 > data.Length) return Array.Empty<string>();
        int stringCount = (int)ReadU32(data, chunkStart + 8);
        uint flags = ReadU32(data, chunkStart + 16);
        bool isUtf8 = (flags & (1 << 8)) != 0;
        int stringsStart = (int)ReadU32(data, chunkStart + 20);
        if (stringCount <= 0 || stringCount > 500_000) return Array.Empty<string>();

        var result = new string[stringCount];
        int offsetsBase = chunkStart + 28;
        int poolBase = chunkStart + stringsStart;
        int chunkEnd = Math.Min(data.Length, chunkStart + chunkSize);

        for (int i = 0; i < stringCount; i++)
        {
            int offPos = offsetsBase + i * 4;
            if (offPos + 4 > chunkEnd) break;
            int strOffset = poolBase + (int)ReadU32(data, offPos);
            if (strOffset < poolBase || strOffset >= chunkEnd) { result[i] = string.Empty; continue; }

            try
            {
                if (isUtf8)
                {
                    int p = strOffset;
                    _ = ReadLength8(data, ref p, chunkEnd); // utf16 len
                    int byteLen = ReadLength8(data, ref p, chunkEnd);
                    if (p + byteLen <= chunkEnd && byteLen >= 0)
                        result[i] = Encoding.UTF8.GetString(data, p, byteLen);
                    else result[i] = string.Empty;
                }
                else
                {
                    int p = strOffset;
                    int charLen = ReadLength16(data, ref p, chunkEnd);
                    int byteLen = charLen * 2;
                    if (p + byteLen <= chunkEnd && byteLen >= 0)
                        result[i] = Encoding.Unicode.GetString(data, p, byteLen);
                    else result[i] = string.Empty;
                }
            }
            catch
            {
                result[i] = string.Empty;
            }
        }
        return result;
    }

    private static int ReadLength8(byte[] d, ref int pos, int limit)
    {
        if (pos >= limit) return 0;
        int b = d[pos++];
        if ((b & 0x80) != 0 && pos < limit)
            b = ((b & 0x7F) << 8) | d[pos++];
        return b;
    }

    private static int ReadLength16(byte[] d, ref int pos, int limit)
    {
        if (pos + 2 > limit) return 0;
        int v = ReadU16(d, pos);
        pos += 2;
        if ((v & 0x8000) != 0 && pos + 2 <= limit)
        {
            v = ((v & 0x7FFF) << 16) | ReadU16(d, pos);
            pos += 2;
        }
        return v;
    }

    private static uint NormalizeColor(byte dataType, uint data)
    {
        return dataType switch
        {
            TYPE_INT_COLOR_ARGB8 => data,
            TYPE_INT_COLOR_RGB8 => 0xFF000000u | (data & 0x00FFFFFFu),
            TYPE_INT_COLOR_ARGB4 => ExpandNibbleColor(data, true),
            TYPE_INT_COLOR_RGB4 => 0xFF000000u | ExpandNibbleColor(data, false),
            _ => data
        };
    }

    private static uint ExpandNibbleColor(uint v, bool hasAlpha)
    {
        uint a = hasAlpha ? ((v >> 12) & 0xF) * 17 : 0xFF;
        uint r = ((v >> 8) & 0xF) * 17;
        uint g = ((v >> 4) & 0xF) * 17;
        uint b = (v & 0xF) * 17;
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static string GetString(string[] pool, int idx)
        => idx >= 0 && idx < pool.Length ? pool[idx] : string.Empty;

    private static ushort ReadU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
    private static uint ReadU32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
}
