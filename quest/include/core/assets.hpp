// Reading environment files from a folder or a .bsenv (zip) package, without ever leaving the folder
// it was given. Nothing is extracted to disk. (Twin of Package.cs.)
#pragma once
#include <cstdint>
#include <filesystem>
#include <map>
#include <memory>
#include <optional>
#include <string>
#include <vector>

namespace ce {

using Bytes = std::vector<uint8_t>;

/// Normalises a relative path; empty if it could escape its root.
std::string safePath(const std::string& path);

class AssetSource {
public:
    virtual ~AssetSource() = default;
    virtual bool exists(const std::string& relativePath) = 0;
    /// Returns false with an empty error when the file does not exist; false with a message when it is too big or damaged.
    virtual bool read(const std::string& relativePath, long long maxBytes, Bytes& out, std::string& error) = 0;
};

class FolderSource : public AssetSource {
public:
    explicit FolderSource(const std::filesystem::path& folder) : root_(folder) {}
    bool exists(const std::string& relativePath) override;
    bool read(const std::string& relativePath, long long maxBytes, Bytes& out, std::string& error) override;
private:
    std::filesystem::path root_;
};

class ZipSource : public AssetSource {
public:
    /// Returns null (and an error) when the file is not a readable zip.
    static std::unique_ptr<ZipSource> open(const std::filesystem::path& file, std::string& error);
    bool exists(const std::string& relativePath) override;
    bool read(const std::string& relativePath, long long maxBytes, Bytes& out, std::string& error) override;
private:
    struct Entry { uint32_t method, crc, compressedSize, size, headerOffset; };
    std::filesystem::path file_;
    std::map<std::string, Entry> entries_;   // lower-case normalised name
};

/// Raw deflate (RFC 1951). Stops with an error when the output would exceed maxBytes.
bool inflateRaw(const uint8_t* data, size_t size, long long maxBytes, Bytes& out, std::string& error);

uint32_t crc32(const uint8_t* data, size_t size);

}  // namespace ce
