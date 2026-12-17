// Generators for the built-in shapes and a small OBJ reader (twin of ObjMesh.cs).
// Output uses Unity's conventions: left-handed, +Y up, clockwise front faces.
#pragma once
#include <string>
#include <string_view>
#include <vector>

#include "core/model.hpp"

namespace ce {

struct MeshData {
    std::vector<Vec3> positions, normals;
    std::vector<float> uvs;             // u,v pairs
    std::vector<int> triangles;
    int vertexCount() const { return (int)positions.size(); }

    static MeshData build(const ObjectDef& o);

    /// Reads an OBJ. OBJ is right-handed, so X is mirrored and the winding reversed, which matches how Unity imports it.
    /// Returns false and sets error when the file is unusable.
    static bool parseObj(std::string_view text, const std::string& name, MeshData& out, std::string& error);

private:
    int add(Vec3 p, Vec3 n, float u, float v);
    void tri(int a, int b, int c) { triangles.push_back(a); triangles.push_back(b); triangles.push_back(c); }
    void quad(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, Vec3 n);
    void face(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 p3, Vec3 n);
    void triangle(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 n);
    void box(Vec3 half);
    void cylinder(float bottom, float top, float height, int segments);
    void sphere(float radius, int segments);
    void ring(float radius, float thickness, int segments, float arcDegrees);
    void disc(float radius, int segments);
    void torus(float radius, float tube, int segments, int tubeSegments);
    void capsule(float radius, float height, int segments);
    void wedge(Vec3 half);
};

}  // namespace ce
