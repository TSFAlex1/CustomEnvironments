#include "core/assets.hpp"

#include <algorithm>
#include <cctype>
#include <cstring>
#include <fstream>

namespace fs = std::filesystem;

namespace ce {

std::string safePath(const std::string& path) {
    if (path.empty()) return {};
    std::string p = path;
    std::replace(p.begin(), p.end(), '\\', '/');
    if (p[0] == '/' || p.find(':') != std::string::npos) return {};
    for (unsigned char c : p) if (c < 0x20) return {};
    std::vector<std::string> parts;
    size_t start = 0;
    while (start <= p.size()) {
        size_t slash = p.find('/', start);
        std::string part = p.substr(start, slash == std::string::npos ? std::string::npos : slash - start);
        if (!part.empty() && part != ".") parts.push_back(part);
        if (slash == std::string::npos) break;
        start = slash + 1;
    }
    if (parts.empty()) return {};
    std::string result;
    for (auto& part : parts) {
        // Windows drops trailing dots and spaces, so ".. " would otherwise slip through.
        auto trimmed = part;
        while (!trimmed.empty() && (trimmed.back() == ' ' || trimmed.back() == '.')) trimmed.pop_back();
        if (trimmed.empty()) return {};
        result += (result.empty() ? "" : "/") + part;
    }
    return result;
}

// ---- folder ----

bool FolderSource::exists(const std::string& relativePath) {
    auto p = safePath(relativePath);
    if (p.empty()) return false;
    std::error_code ec;
    return fs::is_regular_file(root_ / fs::path(p), ec);
}

bool FolderSource::read(const std::string& relativePath, long long maxBytes, Bytes& out, std::string& error) {
    error.clear();
    auto p = safePath(relativePath);
    if (p.empty()) return false;
    auto full = root_ / fs::path(p);
    std::error_code ec;
    if (!fs::is_regular_file(full, ec)) return false;
    auto size = fs::file_size(full, ec);
    if (ec) { error = relativePath + " could not be read"; return false; }
    if ((long long)size > maxBytes) { error = relativePath + " is larger than " + std::to_string(maxBytes / 1024 / 1024) + " MB"; return false; }
    std::ifstream in(full, std::ios::binary);
    if (!in) { error = relativePath + " could not be opened"; return false; }
    out.resize((size_t)size);
    in.read((char*)out.data(), (std::streamsize)size);
    if ((size_t)in.gcount() != (size_t)size) { error = relativePath + " could not be read completely"; return false; }
    return true;
}

// ---- crc32 ----

uint32_t crc32(const uint8_t* data, size_t size) {
    static uint32_t table[256];
    static bool ready = false;
    if (!ready) {
        for (uint32_t i = 0; i < 256; i++) {
            uint32_t c = i;
            for (int k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        ready = true;
    }
    uint32_t crc = 0xFFFFFFFFu;
    for (size_t i = 0; i < size; i++) crc = table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
    return crc ^ 0xFFFFFFFFu;
}

// ---- inflate (after the structure of zlib's "puff") ----

namespace {

struct Huffman {
    uint16_t count[16];
    uint16_t symbol[320];
};

struct State {
    const uint8_t* in;
    size_t inSize, inPos = 0;
    uint32_t bitBuf = 0;
    int bitCnt = 0;
    Bytes* out;
    long long maxBytes;
    std::string error;

    bool fail(const char* why) { if (error.empty()) error = why; return false; }

    bool bits(int need, uint32_t& value) {
        uint32_t val = bitBuf;
        while (bitCnt < need) {
            if (inPos >= inSize) return fail("the compressed data ends too early");
            val |= (uint32_t)in[inPos++] << bitCnt;
            bitCnt += 8;
        }
        bitBuf = val >> need;
        bitCnt -= need;
        value = val & ((1u << need) - 1);
        return true;
    }

    bool decode(const Huffman& h, int& sym) {
        int code = 0, first = 0, index = 0;
        uint32_t bit;
        for (int len = 1; len <= 15; len++) {
            if (!bits(1, bit)) return false;
            code |= (int)bit;
            int count = h.count[len];
            if (code - count < first) { sym = h.symbol[index + (code - first)]; return true; }
            index += count;
            first += count;
            first <<= 1;
            code <<= 1;
        }
        return fail("invalid Huffman code");
    }

    bool put(uint8_t b) {
        if ((long long)out->size() >= maxBytes) return fail("the data is larger than the allowed size");
        out->push_back(b);
        return true;
    }
};

int construct(Huffman& h, const short* length, int n) {
    for (int len = 0; len <= 15; len++) h.count[len] = 0;
    for (int s = 0; s < n; s++) h.count[length[s]]++;
    if (h.count[0] == n) return 0;
    int left = 1;
    for (int len = 1; len <= 15; len++) {
        left <<= 1;
        left -= h.count[len];
        if (left < 0) return left;
    }
    uint16_t offs[16];
    offs[1] = 0;
    for (int len = 1; len < 15; len++) offs[len + 1] = offs[len] + h.count[len];
    for (int s = 0; s < n; s++)
        if (length[s] != 0) h.symbol[offs[length[s]]++] = (uint16_t)s;
    return left;
}

const short kLengthBase[29] = {3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258};
const short kLengthExtra[29] = {0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0};
const short kDistBase[30] = {1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577};
const short kDistExtra[30] = {0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13};

bool codes(State& s, const Huffman& lencode, const Huffman& distcode) {
    int symbol;
    while (true) {
        if (!s.decode(lencode, symbol)) return false;
        if (symbol < 256) { if (!s.put((uint8_t)symbol)) return false; }
        else if (symbol == 256) return true;
        else {
            symbol -= 257;
            if (symbol >= 29) return s.fail("invalid length code");
            uint32_t extra;
            if (!s.bits(kLengthExtra[symbol], extra)) return false;
            int len = kLengthBase[symbol] + (int)extra;
            int dsym;
            if (!s.decode(distcode, dsym)) return false;
            if (dsym >= 30) return s.fail("invalid distance code");
            if (!s.bits(kDistExtra[dsym], extra)) return false;
            size_t dist = (size_t)kDistBase[dsym] + extra;
            if (dist > s.out->size()) return s.fail("distance is too far back");
            for (int k = 0; k < len; k++) {
                uint8_t b = (*s.out)[s.out->size() - dist];
                if (!s.put(b)) return false;
            }
        }
    }
}

bool stored(State& s) {
    s.bitBuf = 0;
    s.bitCnt = 0;
    if (s.inPos + 4 > s.inSize) return s.fail("the compressed data ends too early");
    uint32_t len = s.in[s.inPos] | (s.in[s.inPos + 1] << 8);
    uint32_t nlen = s.in[s.inPos + 2] | (s.in[s.inPos + 3] << 8);
    s.inPos += 4;
    if (len != (~nlen & 0xFFFF)) return s.fail("stored block length check failed");
    if (s.inPos + len > s.inSize) return s.fail("the compressed data ends too early");
    for (uint32_t k = 0; k < len; k++) if (!s.put(s.in[s.inPos++])) return false;
    return true;
}

bool fixedBlock(State& s) {
    static Huffman lencode, distcode;
    static bool ready = false;
    if (!ready) {
        short lengths[320];
        int sym = 0;
        for (; sym < 144; sym++) lengths[sym] = 8;
        for (; sym < 256; sym++) lengths[sym] = 9;
        for (; sym < 280; sym++) lengths[sym] = 7;
        for (; sym < 288; sym++) lengths[sym] = 8;
        construct(lencode, lengths, 288);
        for (sym = 0; sym < 30; sym++) lengths[sym] = 5;
        construct(distcode, lengths, 30);
        ready = true;
    }
    return codes(s, lencode, distcode);
}

bool dynamicBlock(State& s) {
    static const short order[19] = {16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15};
    uint32_t nlen, ndist, ncode;
    if (!s.bits(5, nlen) || !s.bits(5, ndist) || !s.bits(4, ncode)) return false;
    nlen += 257; ndist += 1; ncode += 4;
    if (nlen > 286 || ndist > 30) return s.fail("too many length or distance codes");
    short lengths[320];
    uint32_t v;
    int index;
    for (index = 0; index < (int)ncode; index++) { if (!s.bits(3, v)) return false; lengths[order[index]] = (short)v; }
    for (; index < 19; index++) lengths[order[index]] = 0;
    Huffman lencode, distcode;
    if (construct(lencode, lengths, 19) != 0) return s.fail("incomplete code length code");
    index = 0;
    while (index < (int)(nlen + ndist)) {
        int symbol;
        if (!s.decode(lencode, symbol)) return false;
        if (symbol < 16) lengths[index++] = (short)symbol;
        else {
            short len = 0;
            uint32_t rep;
            if (symbol == 16) {
                if (index == 0) return s.fail("repeat with no previous length");
                len = lengths[index - 1];
                if (!s.bits(2, rep)) return false;
                rep += 3;
            } else if (symbol == 17) { if (!s.bits(3, rep)) return false; rep += 3; }
            else { if (!s.bits(7, rep)) return false; rep += 11; }
            if (index + (int)rep > (int)(nlen + ndist)) return s.fail("too many lengths");
            while (rep--) lengths[index++] = len;
        }
    }
    if (lengths[256] == 0) return s.fail("no end-of-block code");
    int err = construct(lencode, lengths, (int)nlen);
    if (err != 0 && (err < 0 || (int)nlen - lencode.count[0] != 1)) return s.fail("bad literal/length code");
    err = construct(distcode, lengths + nlen, (int)ndist);
    if (err != 0 && (err < 0 || (int)ndist - distcode.count[0] != 1)) return s.fail("bad distance code");
    return codes(s, lencode, distcode);
}

}  // namespace

bool inflateRaw(const uint8_t* data, size_t size, long long maxBytes, Bytes& out, std::string& error) {
    State s{data, size};
    s.out = &out;
    s.maxBytes = maxBytes;
    out.clear();
    uint32_t last, type;
    do {
        if (!s.bits(1, last) || !s.bits(2, type)) { error = s.error; return false; }
        bool ok;
        if (type == 0) ok = stored(s);
        else if (type == 1) ok = fixedBlock(s);
        else if (type == 2) ok = dynamicBlock(s);
        else ok = s.fail("invalid block type");
        if (!ok) { error = s.error; return false; }
    } while (!last);
    return true;
}

// ---- zip ----

namespace {
uint16_t u16(const uint8_t* p) { return (uint16_t)(p[0] | (p[1] << 8)); }
uint32_t u32(const uint8_t* p) { return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24); }
std::string lower(std::string s) { for (auto& c : s) c = (char)std::tolower((unsigned char)c); return s; }
}  // namespace

std::unique_ptr<ZipSource> ZipSource::open(const fs::path& file, std::string& error) {
    std::ifstream in(file, std::ios::binary);
    if (!in) { error = "the file could not be opened"; return nullptr; }
    in.seekg(0, std::ios::end);
    long long size = in.tellg();
    if (size < 22) { error = "it is not a zip file"; return nullptr; }
    // The end-of-central-directory record is in the last 64 KiB + 22 bytes.
    long long tailSize = std::min<long long>(size, 65535 + 22);
    Bytes tail((size_t)tailSize);
    in.seekg(size - tailSize);
    in.read((char*)tail.data(), tailSize);
    long long eocd = -1;
    for (long long i = tailSize - 22; i >= 0; i--)
        if (u32(&tail[(size_t)i]) == 0x06054b50u) { eocd = i; break; }
    if (eocd < 0) { error = "it is not a zip file"; return nullptr; }
    uint32_t count = u16(&tail[(size_t)eocd + 10]);
    uint32_t dirSize = u32(&tail[(size_t)eocd + 12]);
    uint32_t dirOffset = u32(&tail[(size_t)eocd + 16]);
    if (count == 0xFFFF || dirSize == 0xFFFFFFFFu || dirOffset == 0xFFFFFFFFu) { error = "zip64 packages are not supported"; return nullptr; }
    if ((long long)dirOffset + dirSize > size) { error = "the zip directory is damaged"; return nullptr; }
    Bytes dir(dirSize);
    in.seekg(dirOffset);
    in.read((char*)dir.data(), dirSize);

    auto zip = std::unique_ptr<ZipSource>(new ZipSource());
    zip->file_ = file;
    size_t pos = 0;
    for (uint32_t i = 0; i < count; i++) {
        if (pos + 46 > dir.size() || u32(&dir[pos]) != 0x02014b50u) { error = "the zip directory is damaged"; return nullptr; }
        uint32_t flags = u16(&dir[pos + 8]);
        Entry e;
        e.method = u16(&dir[pos + 10]);
        e.crc = u32(&dir[pos + 16]);
        e.compressedSize = u32(&dir[pos + 20]);
        e.size = u32(&dir[pos + 24]);
        e.headerOffset = u32(&dir[pos + 42]);
        uint32_t nameLen = u16(&dir[pos + 28]), extraLen = u16(&dir[pos + 30]), commentLen = u16(&dir[pos + 32]);
        if (pos + 46 + nameLen + extraLen + commentLen > dir.size()) { error = "the zip directory is damaged"; return nullptr; }
        std::string name((const char*)&dir[pos + 46], nameLen);
        pos += 46 + nameLen + extraLen + commentLen;
        (void)flags;
        if (name.empty() || name.back() == '/') continue;
        auto normal = safePath(name);
        if (normal.empty()) continue;
        zip->entries_.emplace(lower(normal), e);   // the first entry with a name wins
    }
    return zip;
}

bool ZipSource::exists(const std::string& relativePath) {
    auto p = safePath(relativePath);
    return !p.empty() && entries_.count(lower(p)) > 0;
}

bool ZipSource::read(const std::string& relativePath, long long maxBytes, Bytes& out, std::string& error) {
    error.clear();
    auto p = safePath(relativePath);
    if (p.empty()) return false;
    auto it = entries_.find(lower(p));
    if (it == entries_.end()) return false;
    auto& e = it->second;
    std::ifstream in(file_, std::ios::binary);
    if (!in) { error = "the package could not be opened"; return false; }
    uint8_t header[30];
    in.seekg(e.headerOffset);
    in.read((char*)header, 30);
    if (in.gcount() != 30 || u32(header) != 0x04034b50u) { error = relativePath + " is damaged inside the package"; return false; }
    long long dataStart = (long long)e.headerOffset + 30 + u16(header + 26) + u16(header + 28);
    Bytes raw(e.compressedSize);
    in.seekg(dataStart);
    in.read((char*)raw.data(), e.compressedSize);
    if (in.gcount() != (std::streamsize)e.compressedSize) { error = relativePath + " is cut off inside the package"; return false; }
    if (e.method == 0) {
        if ((long long)raw.size() > maxBytes) { error = relativePath + " is larger than " + std::to_string(maxBytes / 1024 / 1024) + " MB"; return false; }
        out = std::move(raw);
    } else if (e.method == 8) {
        // The declared length can lie, so count what actually comes out.
        std::string why;
        if (!inflateRaw(raw.data(), raw.size(), maxBytes, out, why)) {
            error = relativePath + (why.find("larger") != std::string::npos ? " is larger than " + std::to_string(maxBytes / 1024 / 1024) + " MB" : " is damaged inside the package (" + why + ")");
            return false;
        }
    } else { error = relativePath + " uses a compression method this mod cannot read"; return false; }
    if (crc32(out.data(), out.size()) != e.crc) { error = relativePath + " is damaged inside the package (checksum)"; return false; }
    return true;
}

}  // namespace ce
