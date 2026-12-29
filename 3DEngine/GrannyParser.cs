using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public unsafe class GrannyParser
{
    private const string DllName = "granny2_x64.dll";

    // Dekompresja Oodle0 / Oodle1 (Compression == 1 lub 2)
    [DllImport(DllName, CallingConvention = CallingConvention.Winapi)]
    public static extern int GrannyDecompressData(
        int format,
        [MarshalAs(UnmanagedType.Bool)] bool fileIsByteReversed,
        int compressedBytesSize,
        byte* compressedBytes,
        int stop0,
        int stop1,
        int decompressedBytesSize,
        byte* decompressedBytes);

    // Dekompresja przyrostowa BitKnit (Compression == 3 lub 4 - standard w D2R)
    [DllImport(DllName, CallingConvention = CallingConvention.Winapi)]
    public static extern IntPtr GrannyBeginFileDecompression(
        int format,
        [MarshalAs(UnmanagedType.Bool)] bool fileIsByteReversed,
        int decompressedBytesSize,
        byte* decompressedBytes,
        int workMemSize,
        byte* workMemBuffer);

    [DllImport(DllName, CallingConvention = CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GrannyDecompressIncremental(
        IntPtr state,
        int compressedBytesSize,
        byte* compressedBytes);

    [DllImport(DllName, CallingConvention = CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GrannyEndFileDecompression(IntPtr state);

    public static byte[] DecompressSection(
        byte[] fileData,
        int dataOffset,
        int compressedSize,
        int decompressedSize,
        int compressionType,
        int stop0 = 0,
        int stop1 = 0)
    {
        if (compressionType == 0)
        {
            byte[] raw = new byte[compressedSize];
            Buffer.BlockCopy(fileData, dataOffset, raw, 0, compressedSize);
            return raw;
        }

        byte[] output = new byte[decompressedSize];

        fixed (byte* pFile = fileData)
        fixed (byte* pOut = output)
        {
            byte* pSrc = pFile + dataOffset;

            if (compressionType == 1 || compressionType == 2)
            {
                int res = GrannyDecompressData(
                    compressionType, false, compressedSize, pSrc, stop0, stop1, decompressedSize, pOut);

                if (res == 0)
                    throw new Exception("Błąd dekompresji Oodle w granny2_x64.dll.");
            }
            else if (compressionType == 3 || compressionType == 4)
            {
                const int workMemSize = 0x4000;
                byte* pWorkMem = stackalloc byte[workMemSize]; // Alokacja na stosie - zero narzutu GC

                IntPtr state = GrannyBeginFileDecompression(
                    compressionType, false, decompressedSize, pOut, workMemSize, pWorkMem);

                if (state == IntPtr.Zero)
                    throw new Exception("Nie udało się zainicjować dekompresji BitKnit.");

                int pos = 0;
                while (pos < compressedSize)
                {
                    int chunkSize = Math.Min(compressedSize - pos, 0x2000);
                    if (!GrannyDecompressIncremental(state, chunkSize, pSrc + pos))
                        throw new Exception("Błąd podczas dekompresji paczki BitKnit.");
                    pos += chunkSize;
                }

                if (!GrannyEndFileDecompression(state))
                    throw new Exception("Błąd finalizacji dekompresji BitKnit.");
            }
        }

        return output;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public unsafe struct GrannyFileHeader
    {
        public fixed byte Magic[16];
        public uint HeaderSize;
        public uint Format;
        public fixed uint Reserved[2];

        // HeaderInfo (od wersji 7)
        public uint Version;
        public uint FileSize;
        public uint Crc32;
        public uint SectionsOffset; // Relatywny względem pola Version (bajt 32)
        public uint SectionsCount;
        public uint TypeSection;
        public uint TypeOffset;
        public uint RootSection;
        public uint RootOffset;
        public uint Tag;
        public fixed uint Extra[4];
        public uint StringTableCrc;
        public uint Reserved1;
        public uint Reserved2;
        public uint Reserved3;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct GrannySectionHeader
    {
        public uint Compression;
        public uint DataOffset;
        public uint DataSize;
        public uint DecompressedSize;
        public uint Alignment;
        public uint First16Bit; // Stop0
        public uint First8Bit;  // Stop1
        public uint RelocationsOffset;
        public uint RelocationsCount;
        public uint MarshallingsOffset;
        public uint MarshallingsCount;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct GrannyRelocation
    {
        public uint Offset;
        public uint TargetSection;
        public uint TargetOffset;
    }

    // 44 bajty dla formatu 64-bitowego (odpowiednik klasy MemberDefinition z Pythona)
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public unsafe struct GrannyMemberDefinition64
    {
        public uint Type;
        public ulong StringOffset;
        public ulong DefinitionOffset;
        public uint ArraySize;
        public fixed uint Extra[3];
        public ulong Unk; // Padding/Extra w wersji 64-bit
    }

    public enum MemberType : uint
    {
        None = 0,
        Inline = 1,
        Reference = 2,
        ReferenceToArray = 3,
        ArrayOfReferences = 4,
        VariantReference = 5,
        ReferenceToVariantArray = 7,
        String = 8,
        Transform = 9,
        Real32 = 10,
        Int8 = 11,
        UInt8 = 12,
        BinormalInt8 = 13,
        NormalUInt8 = 14,
        Int16 = 15,
        UInt16 = 16,
        BinormalInt16 = 17,
        NormalUInt16 = 18,
        Int32 = 19,
        UInt32 = 20,
        Real16 = 21,
        EmptyReference = 22
    }

    public static byte[] BuildMemoryImage(byte[] fileData)
    {
        fixed (byte* pFile = fileData)
        {
            GrannyFileHeader* header = (GrannyFileHeader*)pFile;

            // Nagłówki sekcji zaczynają się od pola Version (offset 32) + SectionsOffset
            GrannySectionHeader* sections = (GrannySectionHeader*)(pFile + 32 + header->SectionsOffset);

            // 1. Obliczamy całkowity rozmiar po dekompresji i offsety poszczególnych sekcji
            uint[] sectionOffsets = new uint[header->SectionsCount];
            uint totalSize = 0;

            for (int i = 0; i < header->SectionsCount; i++)
            {
                sectionOffsets[i] = totalSize;
                totalSize += sections[i].DecompressedSize;
            }

            byte[] allDecompressed = new byte[totalSize];

            // 2. Dekompresja wszystkich sekcji do jednego bufora
            for (int i = 0; i < header->SectionsCount; i++)
            {
                if (sections[i].DataSize == 0) continue;

                byte[] secData = DecompressSection(
                    fileData,
                    (int)sections[i].DataOffset,
                    (int)sections[i].DataSize,
                    (int)sections[i].DecompressedSize,
                    (int)sections[i].Compression,
                    (int)sections[i].First16Bit,
                    (int)sections[i].First8Bit);

                Buffer.BlockCopy(secData, 0, allDecompressed, (int)sectionOffsets[i], secData.Length);
            }

            // 3. Aplikowanie relokacji (nadpisywanie wskaźników w buforze)
            fixed (byte* pMem = allDecompressed)
            {
                for (int i = 0; i < header->SectionsCount; i++)
                {
                    uint relCount = sections[i].RelocationsCount;
                    if (relCount == 0) continue;

                    uint relFileOffset = sections[i].RelocationsOffset;
                    byte[] relBytes;

                    if (sections[i].Compression == 3 || sections[i].Compression == 4)
                    {
                        uint compressedRelSize = *(uint*)(pFile + relFileOffset);
                        relBytes = DecompressSection(
                            fileData,
                            (int)(relFileOffset + 4),
                            (int)compressedRelSize,
                            (int)(relCount * sizeof(GrannyRelocation)),
                            (int)sections[i].Compression);
                    }
                    else
                    {
                        int byteLen = (int)(relCount * sizeof(GrannyRelocation));
                        relBytes = new byte[byteLen];
                        Buffer.BlockCopy(fileData, (int)relFileOffset, relBytes, 0, byteLen);
                    }

                    fixed (byte* pRelBytes = relBytes)
                    {
                        GrannyRelocation* rels = (GrannyRelocation*)pRelBytes;
                        for (int r = 0; r < relCount; r++)
                        {
                            uint srcOffset = sectionOffsets[i] + rels[r].Offset;
                            uint targetOffset = sectionOffsets[rels[r].TargetSection] + rels[r].TargetOffset;

                            // Wpisujemy offset docelowy względem początku allDecompressed.
                            // Uwaga: skrypt Pythona nadpisuje 4 bajty (uint), nawet w 64-bitowych plikach D2R,
                            // ponieważ górne 4 bajty wskaźnika w pliku są wyzerowane!
                            *(uint*)(pMem + srcOffset) = targetOffset;
                        }
                    }
                }
            }

            return allDecompressed;
        }
    }

    public struct GrannyNode
    {
        public byte* BaseMem;
        public ulong Offset;
        public List<(string Name, GrannyMemberDefinition64 Def)> Members;
        // Pomocnicza metoda do odczytu ciągu znaków UTF-8 zakończonego '\0' z dowolnego miejsca bufora
        public static string ReadNullTerminatedString(byte* pMem, ulong offset)
        {
            if (offset == 0) return string.Empty;
            byte* pStr = pMem + offset;
            int len = 0;
            while (pStr[len] != 0) len++;
            return Encoding.UTF8.GetString(pStr, len);
        }

        // Odczyt listy pól struktury (odpowiednik readSubStructV2 z Pythona)
        public static List<(string Name, GrannyMemberDefinition64 Def)> ReadStructDefinition(byte* pMem, ulong definitionOffset)
        {
            var members = new List<(string, GrannyMemberDefinition64)>();
            GrannyMemberDefinition64* pDef = (GrannyMemberDefinition64*)(pMem + definitionOffset);

            while (pDef->Type != (uint)MemberType.None)
            {
                string name = ReadNullTerminatedString(pMem, pDef->StringOffset);
                members.Add((name, *pDef));
                pDef++; // Przesuwa wskaźnik o dokładnie sizeof(GrannyMemberDefinition64) = 44 bajty!
            }

            return members;
        }

        public GrannyNode(byte* baseMem, ulong offset, ulong typeDefOffset)
        {
            BaseMem = baseMem;
            Offset = offset;
            Members = ReadStructDefinition(baseMem, typeDefOffset);
        }

        // Rozmiar pojedynczego elementu w bajtach (dla formatu 64-bit)
        public static int GetMemberSize(byte* pMem, GrannyMemberDefinition64 def)
        {
            int count = def.ArraySize > 0 ? (int)def.ArraySize : 1;
            int unitSize = (MemberType)def.Type switch
            {
                MemberType.Inline => CalculateStructSize(pMem, def.DefinitionOffset),
                MemberType.Reference => 8,
                MemberType.ReferenceToArray => 12,        // uint32 Count + uint64 Offset
                MemberType.ArrayOfReferences => 12,       // uint32 Count + uint64 Offset
                MemberType.VariantReference => 16,        // uint64 TypeOffset + uint64 DataOffset
                MemberType.ReferenceToVariantArray => 20, // uint64 TypeOffset + uint32 Count + uint64 DataOffset
                MemberType.String => 8,
                MemberType.Transform => 68,               // uint32 Flags + 3*float + 4*float + 9*float
                MemberType.Real32 or MemberType.Int32 or MemberType.UInt32 => 4,
                MemberType.Int16 or MemberType.UInt16 or
                MemberType.BinormalInt16 or MemberType.NormalUInt16 or
                MemberType.Real16 => 2,
                MemberType.Int8 or MemberType.UInt8 or
                MemberType.BinormalInt8 or MemberType.NormalUInt8 => 1,
                _ => 0
            };
            return unitSize * count;
        }

        public static int CalculateStructSize(byte* pMem, ulong typeDefOffset)
        {
            var list = ReadStructDefinition(pMem, typeDefOffset);
            int size = 0;
            foreach (var (_, def) in list)
                size += GetMemberSize(pMem, def);
            return size;
        }

        // Znajduje offset pola o podanej nazwie wewnątrz bieżącej struktury
        public bool TryGetField(string name, out ulong fieldOffset, out GrannyMemberDefinition64 def)
        {
            ulong current = Offset;
            foreach (var (mName, mDef) in Members)
            {
                if (mName == name)
                {
                    fieldOffset = current;
                    def = mDef;
                    return true;
                }
                current += (ulong)GetMemberSize(BaseMem, mDef);
            }
            fieldOffset = 0;
            def = default;
            return false;
        }

        public string GetString(string name)
        {
            if (!TryGetField(name, out ulong fOfs, out _)) return string.Empty;
            ulong strPtr = *(ulong*)(BaseMem + fOfs);
            return ReadNullTerminatedString(BaseMem, strPtr);
        }

        public float GetFloat(string name, float defaultVal = 0f)
        {
            if (!TryGetField(name, out ulong fOfs, out _)) return defaultVal;
            return *(float*)(BaseMem + fOfs);
        }

        public int GetInt(string name, int defaultVal = 0)
        {
            if (!TryGetField(name, out ulong fOfs, out _)) return defaultVal;
            return *(int*)(BaseMem + fOfs);
        }

        // Podąża za pojedynczym wskaźnikiem (Type == Reference) lub VariantReference
        public GrannyNode? FollowReference(string name)
        {
            if (!TryGetField(name, out ulong fOfs, out var def)) return null;

            if (def.Type == (uint)MemberType.Reference)
            {
                ulong targetOfs = *(ulong*)(BaseMem + fOfs);
                if (targetOfs == 0 || def.DefinitionOffset == 0) return null;
                return new GrannyNode(BaseMem, targetOfs, def.DefinitionOffset);
            }
            if (def.Type == (uint)MemberType.VariantReference)
            {
                ulong typeOfs = *(ulong*)(BaseMem + fOfs);
                ulong targetOfs = *(ulong*)(BaseMem + fOfs + 8);
                if (typeOfs == 0 || targetOfs == 0) return null;
                return new GrannyNode(BaseMem, targetOfs, typeOfs);
            }
            return null;
        }

        // Zwraca tablicę kursorów dla pól typu ReferenceToArray (Type 3) oraz ArrayOfReferences (Type 4)
        public GrannyNode[] FollowArray(string name)
        {
            if (!TryGetField(name, out ulong fOfs, out var def)) return Array.Empty<GrannyNode>();

            ulong typeDefOffset = def.DefinitionOffset;
            ulong dataHeaderOfs = fOfs;

            // Typ 7 (ReferenceToVariantArray) ma najpierw 8-bajtowy wskaźnik na definicję typu wierzchołka
            if (def.Type == (uint)MemberType.ReferenceToVariantArray)
            {
                typeDefOffset = *(ulong*)(BaseMem + fOfs);
                dataHeaderOfs = fOfs + 8;
            }

            uint count = *(uint*)(BaseMem + dataHeaderOfs);
            ulong arrayOfs = *(ulong*)(BaseMem + dataHeaderOfs + 4);

            if (count == 0 || arrayOfs == 0 || typeDefOffset == 0)
                return Array.Empty<GrannyNode>();

            var result = new GrannyNode[count];
            var subMembers = ReadStructDefinition(BaseMem, typeDefOffset);

            if (def.Type == (uint)MemberType.ReferenceToArray ||
                def.Type == (uint)MemberType.ReferenceToVariantArray)
            {
                int elemSize = CalculateStructSize(BaseMem, typeDefOffset);
                for (int i = 0; i < count; i++)
                {
                    result[i] = new GrannyNode
                    {
                        BaseMem = BaseMem,
                        Offset = arrayOfs + (ulong)(i * elemSize),
                        Members = subMembers
                    };
                }
            }
            else if (def.Type == (uint)MemberType.ArrayOfReferences)
            {
                ulong* ptrArray = (ulong*)(BaseMem + arrayOfs);
                for (int i = 0; i < count; i++)
                {
                    if (ptrArray[i] == 0) continue;
                    result[i] = new GrannyNode
                    {
                        BaseMem = BaseMem,
                        Offset = ptrArray[i],
                        Members = subMembers
                    };
                }
            }

            return result;
        }
    }

}

