#include "core/mesh.hpp"

#include <cmath>
#include <cstdlib>
#include <map>
#include <sstream>

namespace ce {

namespace {
constexpr double kPi = 3.14159265358979323846;

Vec3 cross(Vec3 a, Vec3 b) { return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x}; }
float dot(Vec3 a, Vec3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
Vec3 unit(Vec3 v) {
    float l = (float)std::sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
    return l > 1e-9f ? v * (1.f / l) : Vec3(0, 1, 0);
}
}  // namespace

int MeshData::add(Vec3 p, Vec3 n, float u, float v) {
    positions.push_back(p); normals.push_back(n); uvs.push_back(u); uvs.push_back(v);
    return (int)positions.size() - 1;
}

/// A quad given bottom-left, bottom-right, top-right, top-left as seen from the front.
void MeshData::quad(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, Vec3 n) {
    int a = add(bl, n, 0, 0), b = add(br, n, 1, 0), c = add(tr, n, 1, 1), d = add(tl, n, 0, 1);
    tri(a, c, b); tri(a, d, c);
}

MeshData MeshData::build(const ObjectDef& o) {
    MeshData m;
    switch (o.type) {
        case ShapeType::Box: m.box(o.size * 0.5f); break;
        case ShapeType::Quad: {
            // Faces -Z, i.e. towards the player when placed in front of them.
            float x = o.size.x / 2, y = o.size.y / 2;
            m.quad({-x, -y, 0}, {x, -y, 0}, {x, y, 0}, {-x, y, 0}, {0, 0, -1});
            break;
        }
        case ShapeType::Plane: {
            float x = o.size.x / 2, z = o.size.z / 2;
            m.quad({-x, 0, -z}, {x, 0, -z}, {x, 0, z}, {-x, 0, z}, {0, 1, 0});
            break;
        }
        case ShapeType::Cylinder: m.cylinder(o.radius, o.topRadius < 0 ? o.radius : o.topRadius, o.height, o.segments); break;
        case ShapeType::Sphere: m.sphere(o.radius, o.segments); break;
        case ShapeType::Ring: m.ring(o.radius, o.thickness, o.segments, o.arc); break;
        case ShapeType::Disc: m.disc(o.radius, o.segments); break;
        case ShapeType::Cone: m.cylinder(o.radius, 0.0001f, o.height, o.segments); break;
        case ShapeType::Torus: m.torus(o.radius, std::max(0.001f, o.thickness / 2), o.segments, std::max(6, std::min(32, o.segments / 2))); break;
        case ShapeType::Capsule: m.capsule(o.radius, std::max(o.height, o.radius * 2), o.segments); break;
        case ShapeType::Wedge: m.wedge(o.size * 0.5f); break;
        case ShapeType::Laser:
            // A thin rod from the origin along +Y: the stand-in when the loaded environment has no beam to copy.
            m.cylinder(o.width / 2, o.width / 2, o.length, 5);
            for (auto& p : m.positions) p.y += o.length / 2;
            break;
        default: break;
    }
    return m;
}

void MeshData::box(Vec3 h) {
    float x = h.x, y = h.y, z = h.z;
    quad({-x, -y, -z}, {x, -y, -z}, {x, y, -z}, {-x, y, -z}, {0, 0, -1});
    quad({x, -y, z}, {-x, -y, z}, {-x, y, z}, {x, y, z}, {0, 0, 1});
    quad({x, -y, -z}, {x, -y, z}, {x, y, z}, {x, y, -z}, {1, 0, 0});
    quad({-x, -y, z}, {-x, -y, -z}, {-x, y, -z}, {-x, y, z}, {-1, 0, 0});
    quad({-x, y, -z}, {x, y, -z}, {x, y, z}, {-x, y, z}, {0, 1, 0});
    quad({-x, -y, z}, {x, -y, z}, {x, -y, -z}, {-x, -y, -z}, {0, -1, 0});
}

void MeshData::cylinder(float bottom, float top, float height, int segments) {
    float half = height / 2;
    for (int i = 0; i < segments; i++) {
        double a = 2 * kPi * i / segments, b = 2 * kPi * (i + 1) / segments;
        Vec3 da((float)std::cos(a), 0, (float)std::sin(a));
        Vec3 db((float)std::cos(b), 0, (float)std::sin(b));
        Vec3 n = unit(da + db);
        quad(da * bottom + Vec3(0, -half, 0), db * bottom + Vec3(0, -half, 0), db * top + Vec3(0, half, 0), da * top + Vec3(0, half, 0), n);
        Vec3 up(0, 1, 0), down(0, -1, 0);
        int c = add({0, half, 0}, up, 0.5f, 0.5f);
        int t1 = add(da * top + Vec3(0, half, 0), up, 0, 0);
        int t2 = add(db * top + Vec3(0, half, 0), up, 1, 0);
        tri(c, t2, t1);
        int d = add({0, -half, 0}, down, 0.5f, 0.5f);
        int u1 = add(da * bottom + Vec3(0, -half, 0), down, 0, 0);
        int u2 = add(db * bottom + Vec3(0, -half, 0), down, 1, 0);
        tri(d, u1, u2);
    }
}

void MeshData::sphere(float radius, int segments) {
    int rows = std::max(3, segments / 2);
    int first = vertexCount();
    for (int r = 0; r <= rows; r++) {
        float v = (float)r / rows;
        double lat = kPi * (v - 0.5);
        for (int s = 0; s <= segments; s++) {
            float u = (float)s / segments;
            double lon = 2 * kPi * u;
            Vec3 n((float)(std::cos(lat) * std::cos(lon)), (float)std::sin(lat), (float)(std::cos(lat) * std::sin(lon)));
            add(n * radius, n, u, v);
        }
    }
    for (int r = 0; r < rows; r++)
        for (int s = 0; s < segments; s++) {
            int a = first + r * (segments + 1) + s, b = a + 1, c = a + segments + 1, d = c + 1;
            tri(a, c, b); tri(b, c, d);
        }
}

/// A flat polygonal ring in the XY plane (facing the player), with a square cross-section.
void MeshData::ring(float radius, float thickness, int segments, float arcDegrees) {
    double arc = arcDegrees * kPi / 180;
    float inner = radius - thickness / 2, outer = radius + thickness / 2, half = thickness / 2;
    for (int i = 0; i < segments; i++) {
        double a = kPi / 2 + arc * i / segments, b = kPi / 2 + arc * (i + 1) / segments;
        Vec3 da((float)std::cos(a), (float)std::sin(a), 0);
        Vec3 db((float)std::cos(b), (float)std::sin(b), 0);
        Vec3 n = unit(da + db);
        auto fwd = [](Vec3 d, float r, float z) { return Vec3(d.x * r, d.y * r, z); };
        face(fwd(da, inner, -half), fwd(db, inner, -half), fwd(db, outer, -half), fwd(da, outer, -half), {0, 0, -1});
        face(fwd(da, outer, half), fwd(db, outer, half), fwd(db, inner, half), fwd(da, inner, half), {0, 0, 1});
        face(fwd(da, outer, -half), fwd(db, outer, -half), fwd(db, outer, half), fwd(da, outer, half), n);
        face(fwd(da, inner, half), fwd(db, inner, half), fwd(db, inner, -half), fwd(da, inner, -half), n * -1.f);
    }
}

/// A filled circle in the XZ plane, facing up.
void MeshData::disc(float radius, int segments) {
    Vec3 up(0, 1, 0);
    int centre = add({0, 0, 0}, up, 0.5f, 0.5f);
    for (int i = 0; i < segments; i++) {
        double a = 2 * kPi * i / segments, b = 2 * kPi * (i + 1) / segments;
        int p1 = add({(float)std::cos(a) * radius, 0, (float)std::sin(a) * radius}, up, (float)(0.5 + std::cos(a) / 2), (float)(0.5 + std::sin(a) / 2));
        int p2 = add({(float)std::cos(b) * radius, 0, (float)std::sin(b) * radius}, up, (float)(0.5 + std::cos(b) / 2), (float)(0.5 + std::sin(b) / 2));
        tri(centre, p2, p1);
    }
}

/// A donut in the XY plane (facing the player). radius = middle of the tube, tube = tube radius.
void MeshData::torus(float radius, float tube, int segments, int tubeSegments) {
    int first = vertexCount();
    for (int i = 0; i <= segments; i++) {
        float u = (float)i / segments;
        double a = kPi / 2 + 2 * kPi * u;
        Vec3 around((float)std::cos(a), (float)std::sin(a), 0);
        for (int j = 0; j <= tubeSegments; j++) {
            float v = (float)j / tubeSegments;
            double b = 2 * kPi * v;
            Vec3 n = around * (float)std::cos(b) + Vec3(0, 0, (float)std::sin(b));
            add(around * radius + n * tube, n, u, v);
        }
    }
    for (int i = 0; i < segments; i++)
        for (int j = 0; j < tubeSegments; j++) {
            int a = first + i * (tubeSegments + 1) + j, b = a + 1, c = a + tubeSegments + 1, d = c + 1;
            tri(a, c, b); tri(b, c, d);
        }
}

/// A cylinder with round ends; height is the total height.
void MeshData::capsule(float radius, float height, int segments) {
    int rows = std::max(4, segments / 2);
    if (rows % 2 == 1) rows++;
    float offset = height / 2 - radius;
    int first = vertexCount();
    for (int r = 0; r <= rows; r++) {
        float v = (float)r / rows;
        double lat = kPi * (v - 0.5);
        float y = (r <= rows / 2 ? -1.f : 1.f) * offset;
        for (int s = 0; s <= segments; s++) {
            float u = (float)s / segments;
            double lon = 2 * kPi * u;
            Vec3 n((float)(std::cos(lat) * std::cos(lon)), (float)std::sin(lat), (float)(std::cos(lat) * std::sin(lon)));
            add(n * radius + Vec3(0, y, 0), n, u, v);
        }
    }
    for (int r = 0; r < rows; r++)
        for (int s = 0; s < segments; s++) {
            int a = first + r * (segments + 1) + s, b = a + 1, c = a + segments + 1, d = c + 1;
            tri(a, c, b); tri(b, c, d);
        }
}

/// A ramp: full height at the back (+Z), sloping down to nothing at the front (-Z).
void MeshData::wedge(Vec3 h) {
    float x = h.x, y = h.y, z = h.z;
    Vec3 slope = unit({0, 2 * z, -2 * y});
    face({-x, -y, -z}, {x, -y, -z}, {x, -y, z}, {-x, -y, z}, {0, -1, 0});
    face({x, -y, z}, {-x, -y, z}, {-x, y, z}, {x, y, z}, {0, 0, 1});
    face({-x, -y, -z}, {x, -y, -z}, {x, y, z}, {-x, y, z}, slope);
    triangle({x, -y, -z}, {x, -y, z}, {x, y, z}, {1, 0, 0});
    triangle({-x, -y, z}, {-x, -y, -z}, {-x, y, z}, {-1, 0, 0});
}

void MeshData::triangle(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 n) {
    Vec3 facing = cross(p1 - p0, p2 - p0);
    bool front = dot(facing, n) >= 0;
    int a = add(p0, n, 0, 0), b = add(p1, n, 1, 0), c = add(p2, n, 0.5f, 1);
    if (front) tri(a, b, c); else tri(a, c, b);
}

/// A quad whose winding is chosen so that it faces along n.
void MeshData::face(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 p3, Vec3 n) {
    // In a left-handed system a clockwise triangle (a,b,c) faces along cross(b-a, c-a).
    Vec3 facing = cross(p2 - p0, p1 - p0);
    bool front = dot(facing, n) >= 0;
    int a = add(p0, n, 0, 0), b = add(p1, n, 1, 0), c = add(p2, n, 1, 1), d = add(p3, n, 0, 1);
    if (front) { tri(a, c, b); tri(a, d, c); }
    else { tri(a, b, c); tri(a, c, d); }
}

// ---- OBJ ----

namespace {

std::vector<std::string_view> splitWords(std::string_view line) {
    std::vector<std::string_view> parts;
    size_t i = 0;
    while (i < line.size()) {
        while (i < line.size() && (line[i] == ' ' || line[i] == '\t')) i++;
        size_t start = i;
        while (i < line.size() && line[i] != ' ' && line[i] != '\t') i++;
        if (i > start) parts.push_back(line.substr(start, i - start));
    }
    return parts;
}

bool parseFloat(std::string_view s, float& out) {
    std::string tmp(s);
    char* end = nullptr;
    out = std::strtof(tmp.c_str(), &end);
    return end && *end == '\0' && !tmp.empty();
}

bool parseInt(std::string_view s, int& out) {
    std::string tmp(s);
    if (tmp.empty()) return false;
    char* end = nullptr;
    long v = std::strtol(tmp.c_str(), &end, 10);
    if (!end || *end != '\0' || v > 2000000000L || v < -2000000000L) return false;
    out = (int)v;
    return true;
}

}  // namespace

bool MeshData::parseObj(std::string_view text, const std::string& name, MeshData& mesh, std::string& error) {
    std::vector<Vec3> positions, normals;
    std::vector<std::pair<float, float>> uvs;
    std::map<std::string, int> seen;
    mesh = MeshData();
    int lineNumber = 0;

    auto bad = [&](const std::string& why) { error = name + " line " + std::to_string(lineNumber) + ": " + why; return false; };
    auto index = [&](std::string_view s, int count, int& out) -> bool {
        int i;
        if (!parseInt(s, i)) return false;
        int r = i < 0 ? count + i : i - 1;
        if (r < 0 || r >= count) { error = name + " line " + std::to_string(lineNumber) + ": index " + std::to_string(i) + " is out of range"; return false; }
        out = r;
        return true;
    };

    size_t pos = 0;
    while (pos <= text.size()) {
        size_t eol = text.find('\n', pos);
        std::string_view raw = text.substr(pos, eol == std::string_view::npos ? std::string_view::npos : eol - pos);
        pos = eol == std::string_view::npos ? text.size() + 1 : eol + 1;
        lineNumber++;
        if (!raw.empty() && raw.back() == '\r') raw.remove_suffix(1);
        auto parts = splitWords(raw);
        if (parts.empty() || parts[0][0] == '#') continue;
        auto couldNot = [&]() {
            size_t a = raw.find_first_not_of(" \t"), b = raw.find_last_not_of(" \t");
            return bad("could not read \"" + std::string(raw.substr(a, b - a + 1)) + "\"");
        };

        if (parts[0] == "v") {
            float x, y, z;
            if (parts.size() < 4 || !parseFloat(parts[1], x) || !parseFloat(parts[2], y) || !parseFloat(parts[3], z)) return couldNot();
            positions.push_back({-x, y, z});
        } else if (parts[0] == "vn") {
            float x, y, z;
            if (parts.size() < 4 || !parseFloat(parts[1], x) || !parseFloat(parts[2], y) || !parseFloat(parts[3], z)) return couldNot();
            normals.push_back(unit({-x, y, z}));
        } else if (parts[0] == "vt") {
            float u, v = 0;
            if (parts.size() < 2 || !parseFloat(parts[1], u) || (parts.size() > 2 && !parseFloat(parts[2], v))) return couldNot();
            uvs.push_back({u, v});
        } else if (parts[0] == "f") {
            if (parts.size() < 4) return bad("a face needs at least three corners");
            std::vector<int> corners(parts.size() - 1);
            bool haveFlat = false;
            Vec3 flat;
            for (size_t c = 1; c < parts.size(); c++) {
                // Split on '/' (empty parts are kept).
                std::vector<std::string_view> f;
                size_t start = 0;
                auto word = parts[c];
                while (true) {
                    size_t slash = word.find('/', start);
                    f.push_back(word.substr(start, slash == std::string_view::npos ? std::string_view::npos : slash - start));
                    if (slash == std::string_view::npos) break;
                    start = slash + 1;
                }
                int pi;
                if (!index(f[0], (int)positions.size(), pi)) { if (error.empty()) return couldNot(); return false; }
                bool hasUv = f.size() > 1 && !f[1].empty();
                bool hasNormal = f.size() > 2 && !f[2].empty();
                int ti = -1, ni = -1;
                if (hasUv && !index(f[1], (int)uvs.size(), ti)) { if (error.empty()) return couldNot(); return false; }
                if (hasNormal && !index(f[2], (int)normals.size(), ni)) { if (error.empty()) return couldNot(); return false; }
                Vec3 n;
                if (hasNormal) n = normals[ni];
                else {
                    if (!haveFlat) {
                        int ia, ib, id;
                        std::string_view p1 = parts[1].substr(0, parts[1].find('/')), p2 = parts[2].substr(0, parts[2].find('/')), p3 = parts[3].substr(0, parts[3].find('/'));
                        if (!index(p1, (int)positions.size(), ia) || !index(p2, (int)positions.size(), ib) || !index(p3, (int)positions.size(), id)) return false;
                        // Mirroring X flipped the handedness, hence the order here.
                        flat = unit(cross(positions[ib] - positions[ia], positions[id] - positions[ia]) * -1.f);
                        haveFlat = true;
                    }
                    n = flat;
                }
                std::string key = hasNormal ? std::to_string(pi) + "/" + std::to_string(ti) + "/" + std::to_string(ni) : std::string();
                int vertex;
                auto found = hasNormal ? seen.find(key) : seen.end();
                if (found == seen.end()) {
                    vertex = mesh.add(positions[pi], n, hasUv ? uvs[ti].first : 0.f, hasUv ? uvs[ti].second : 0.f);
                    if (hasNormal) seen[key] = vertex;
                    if (mesh.vertexCount() > limits::kMaxMeshVertices) return bad("more than " + std::to_string(limits::kMaxMeshVertices) + " vertices");
                } else vertex = found->second;
                corners[c - 1] = vertex;
            }
            for (size_t c = 1; c + 1 < corners.size(); c++) {
                mesh.tri(corners[0], corners[c + 1], corners[c]);
                if ((int)mesh.triangles.size() > limits::kMaxMeshVertices * 6) return bad("too many triangles");
            }
        }
    }
    if (mesh.triangles.empty()) { error = name + " contains no faces"; return false; }
    return true;
}

}  // namespace ce
