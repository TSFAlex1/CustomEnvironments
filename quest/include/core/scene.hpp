// Expands repeats into instances (the C++ twin of SceneModel in Animator.cs).
#pragma once
#include <map>
#include <memory>
#include <string>
#include <vector>

#include "core/model.hpp"

namespace ce {

struct SceneNode {
    int index = 0, parent = -1;
    ObjectDef* def = nullptr;
    int repeatIndex = 0;                // index within this object's own repeat
    int inheritedIndex = 0;             // own index, or the nearest repeated ancestor's
    std::string path;
    Vec3 position, rotation, scale;
};

class Selector;

class SceneModel {
public:
    explicit SceneModel(const EnvironmentDefinition& def);
    ~SceneModel();
    SceneModel(const SceneModel&) = delete;
    SceneModel& operator=(const SceneModel&) = delete;

    std::vector<SceneNode> nodes;

    /// Rough world position (ignores parent rotation and scale); used for warnings.
    Vec3 worldPosition(int index) const;

    /// See Selector for the syntax. An invalid selector matches nothing. Results are in node order.
    std::vector<const SceneNode*> match(const std::string& target);

private:
    void add(const std::vector<ObjectPtr>& objects, int parent, const std::string& prefix, int inherited);
    std::map<std::string, std::unique_ptr<Selector>> selectors_;
};

}  // namespace ce
