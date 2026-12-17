// Prints the same digest as tests/digest (C#) so the two can be compared; also has some checks of its own.
// Usage: host_tests <repo root>
#include <cmath>
#include <cstdio>
#include <fstream>
#include <iostream>
#include <sstream>

#include "core/animator.hpp"
#include "core/loader.hpp"
#include "core/mesh.hpp"
#include "core/selector.hpp"

using namespace ce;
namespace fs = std::filesystem;

static std::string F(float v) {
    if (std::fabs(v) < 0.00005f) return "0.0000";
    char buf[64];
    std::snprintf(buf, sizeof buf, "%.4f", (double)v);
    return buf;
}
static std::string V(const Vec3& v) { return F(v.x) + "," + F(v.y) + "," + F(v.z); }

static const char* kindName(MaterialKind k) {
    switch (k) {
        case MaterialKind::Solid: return "Solid";
        case MaterialKind::Unlit: return "Unlit";
        case MaterialKind::Glow: return "Glow";
        default: return "Mirror";
    }
}

static const char* typeName(ShapeType t) {
    static const char* names[] = {"Group", "Box", "Quad", "Plane", "Cylinder", "Sphere", "Ring", "Mesh", "Disc", "Cone", "Torus", "Capsule", "Wedge", "DirectionalLight", "Laser"};
    return names[(int)t];
}

static std::string readFile(const fs::path& p) {
    std::ifstream in(p, std::ios::binary);
    std::stringstream s;
    s << in.rdbuf();
    return s.str();
}

int main(int argc, char** argv) {
    if (argc < 2) { std::fprintf(stderr, "usage: host_tests <repo root>\n"); return 2; }
    fs::path root = argv[1];
    std::string o;
    std::vector<fs::path> paths = {
        root / "examples" / "Environments" / "NeonHighway",
        root / "examples" / "Environments" / "Showcase",
        root / "examples" / "Environments" / "Starter",
        root / "examples" / "SampleMap" / "Custom Environment Demo" / "neon-highway.bsenv",
    };
    fs::path eventsFile = root / "examples" / "SampleMap" / "Custom Environment Demo" / "environment-events.json";
    for (int i = 2; i < argc; i++) paths.push_back(argv[i]);
    std::vector<float> times = {0.f, 1.7f, 5.3f, 12.9f, 33.3f, 60.f};

    for (auto& path : paths) {
        auto loaded = loader::load(path, root / "examples");
        int errors = 0, warnings = 0;
        for (auto& p : loaded->problems.all) (p.severity == Severity::Error ? errors : warnings)++;
        o += "ENV " + path.filename().string() + " ok=" + (loaded->ok() ? "1" : "0") + " err=" + std::to_string(errors) + " warn=" + std::to_string(warnings) + "\n";
        for (auto& p : loaded->problems.all) std::fprintf(stderr, "  %s: %s\n", path.filename().string().c_str(), p.str().c_str());
        auto* def = loaded->definition.get();
        if (!def) continue;
        o += "DEF " + def->id + " name=" + def->name + " materials=" + std::to_string(def->materials.size()) + " events=" + std::to_string(def->events.size()) +
             " autoLights=" + std::to_string(def->autoLights.size()) + " loop=" + F(def->eventLoopBeats) + " textures=" + std::to_string(loaded->textures.size()) +
             " meshes=" + std::to_string(loaded->meshes.size()) + " requires=" + std::to_string(def->requires_.size()) + "\n";
        for (auto& m : def->materials)   // std::map is ordered like the ordinal sort
            o += "MAT " + m.first + " kind=" + kindName(m.second.kind) + " smooth=" + F(m.second.smoothness) + " emission=" + F(m.second.emission) +
                 " tex=" + (m.second.texture.empty() ? "-" : m.second.texture) + "\n";

        std::vector<MovementEvent> mapEvents;
        if (path.extension() == ".bsenv" && fs::exists(eventsFile)) {
            Problems p;
            mapEvents = parser::parseEventsFile(readFile(eventsFile), "environment-events.json", p);
            o += "MAPEVENTS " + std::to_string(mapEvents.size()) + " problems=" + std::to_string(p.all.size()) + "\n";
        }

        SceneModel scene(*def);
        auto song = SongEvents::demo(120);
        Animator animator(*def, scene, song, Palette(), mapEvents);
        std::vector<NodeState> states(scene.nodes.size());
        for (auto& n : scene.nodes) {
            o += "NODE " + std::to_string(n.index) + " " + n.path + " parent=" + std::to_string(n.parent) + " rep=" + std::to_string(n.repeatIndex) +
                 " inh=" + std::to_string(n.inheritedIndex) + " type=" + typeName(n.def->type);
            if (n.def->type != ShapeType::Group && n.def->type != ShapeType::DirectionalLight) {
                MeshData mesh = n.def->type == ShapeType::Mesh ? loaded->meshes[n.def->mesh] : MeshData::build(*n.def);
                o += " verts=" + std::to_string(mesh.vertexCount()) + " tris=" + std::to_string(mesh.triangles.size() / 3);
            }
            o += "\n";
        }
        for (float t : times) {
            animator.evaluate(t, states);
            for (size_t i = 0; i < states.size(); i++) {
                auto& s = states[i];
                o += "T " + F(t) + " " + std::to_string(i) + " v=" + (s.visible ? "1" : "0") + " p=" + V(s.position) + " r=" + V(s.rotation) + " s=" + V(s.scale) +
                     " c=" + F(s.color.r) + "," + F(s.color.g) + "," + F(s.color.b) + "," + F(s.color.a) + " i=" + F(s.intensity) + "\n";
            }
        }
    }

    for (int ti = 0; ti <= (int)ShapeType::Laser; ti++) {
        auto type = (ShapeType)ti;
        if (type == ShapeType::Group || type == ShapeType::Mesh || type == ShapeType::DirectionalLight) continue;
        for (int variant : {0, 1}) {
            ObjectDef d;
            d.type = type;
            if (variant == 1) { d.segments = 7; d.radius = 1.3f; d.height = 2.2f; d.thickness = 0.4f; d.arc = 200; d.topRadius = 0.4f; d.size = Vec3(2, 3, 4); }
            auto m = MeshData::build(d);
            double sp = 0, sn = 0, su = 0;
            long long st = 0;
            for (auto& p : m.positions) sp += p.x * 1.0 + p.y * 2.0 + p.z * 3.0;
            for (auto& n : m.normals) sn += n.x * 1.0 + n.y * 2.0 + n.z * 3.0;
            for (auto u : m.uvs) su += u;
            for (size_t i = 0; i < m.triangles.size(); i++) st += (long long)m.triangles[i] * (long long)(i % 7 + 1);
            o += std::string("SHAPE ") + typeName(type) + " v" + std::to_string(variant) + " verts=" + std::to_string(m.vertexCount()) + " tris=" + std::to_string(m.triangles.size() / 3) +
                 " sp=" + F((float)sp) + " sn=" + F((float)sn) + " su=" + F((float)su) + " st=" + std::to_string(st) + "\n";
        }
    }

    {
        std::string obj = "# a quad\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nvn 0 0 1\nf 1/1/1 2/2/1 3/3/1 4/4/1\nf -4 -3 -2\n";
        MeshData mesh2;
        std::string error;
        if (!MeshData::parseObj(obj, "quad.obj", mesh2, error)) { std::fprintf(stderr, "obj failed: %s\n", error.c_str()); return 1; }
        o += "OBJ verts=" + std::to_string(mesh2.vertexCount()) + " tris=" + std::to_string(mesh2.triangles.size() / 3) + " p1=" + V(mesh2.positions[1]) + " n0=" + V(mesh2.normals[0]) + " tri=";
        for (size_t i = 0; i < mesh2.triangles.size(); i++) o += (i ? "," : "") + std::to_string(mesh2.triangles[i]);
        o += "\n";
    }

    for (const char* s : {"*", "a", "a[2]", "a[1-3]", "a[2-]", "a[even]", "a[odd]", "#t", "type:box", "a,b", "a+#t", "*,!a[0]", "!a", "a[", "", "#", "type:nope", "a[3-1]"}) {
        std::string error;
        auto parsed = Selector::parse(s, error);
        o += std::string("SEL '") + s + "' " + (parsed ? "ok" : "bad:" + error) + "\n";
    }

    // Robustness: damaged input must produce problems, never a crash. Output goes to stderr only.
    {
        auto text = readFile(paths[0] / "environment.json");
        int parsedOk = 0, rejected = 0;
        for (size_t cut = 0; cut < text.size(); cut += 7) {
            Problems p;
            auto def = parser::parseEnvironment(std::string_view(text).substr(0, cut), p);
            (def && !p.hasErrors() ? parsedOk : rejected)++;
        }
        unsigned seed = 12345;
        for (int round = 0; round < 400; round++) {
            std::string copy = text;
            for (int k = 0; k < 1 + round % 6; k++) { seed = seed * 1664525u + 1013904223u; copy[(seed >> 8) % copy.size()] = (char)(seed >> 24); }
            Problems p;
            auto def = parser::parseEnvironment(copy, p);
            (def && !p.hasErrors() ? parsedOk : rejected)++;
        }
        auto zip = readFile(paths[3]);
        int zipGood = 0, zipBad = 0;
        fs::path temp = fs::temp_directory_path() / "ce-fuzz.bsenv";
        for (int round = 0; round < 300; round++) {
            std::string copy = zip;
            for (int k = 0; k < 4; k++) { seed = seed * 1664525u + 1013904223u; copy[(seed >> 8) % copy.size()] = (char)(seed >> 24); }
            if (round % 5 == 0) copy.resize(copy.size() * (round % 7 + 1) / 8);
            { std::ofstream out(temp, std::ios::binary | std::ios::trunc); out.write(copy.data(), (std::streamsize)copy.size()); }
            auto loaded = loader::load(temp, root / "examples");
            (loaded->ok() ? zipGood : zipBad)++;
        }
        std::error_code ec;
        fs::remove(temp, ec);
        std::fprintf(stderr, "robustness: json %d accepted / %d rejected, zip %d loaded / %d rejected, no crash\n", parsedOk, rejected, zipGood, zipBad);
    }
    std::fwrite(o.data(), 1, o.size(), stdout);
    return 0;
}
