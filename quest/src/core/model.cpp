#include "core/model.hpp"

#include <cctype>

namespace ce {

namespace format {
const char* const kFeatures[] = {"textures", "objMeshes", "movementEvents", "groupLights", "litMaterials", "mirrors", "directionalLights", "selectors", "lasers"};
const int kFeatureCount = 9;
}  // namespace format

static const char* const kShapeNames[] = {"group", "box", "quad", "plane", "cylinder", "sphere", "ring", "mesh", "disc", "cone", "torus", "capsule", "wedge", "directionallight", "laser"};

const char* shapeName(ShapeType t) { return kShapeNames[(int)t]; }

bool tryParseShape(const std::string& name, ShapeType& out) {
    if (name.empty() || std::isdigit((unsigned char)name[0])) return false;
    std::string lower;
    for (char c : name) lower += (char)std::tolower((unsigned char)c);
    for (int i = 0; i < 15; i++)
        if (lower == kShapeNames[i]) { out = (ShapeType)i; return true; }
    return false;
}

std::vector<ObjectDef*> EnvironmentDefinition::allObjects() const {
    std::vector<ObjectDef*> result;
    std::vector<ObjectDef*> stack;
    for (auto it = objects.rbegin(); it != objects.rend(); ++it) stack.push_back(it->get());
    while (!stack.empty()) {
        auto* o = stack.back();
        stack.pop_back();
        result.push_back(o);
        for (auto it = o->children.rbegin(); it != o->children.rend(); ++it) stack.push_back(it->get());
    }
    return result;
}

}  // namespace ce
