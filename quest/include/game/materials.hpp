// Materials made from shaders the game already ships, so no asset bundle is needed.
//   solid  -> the game's own lit shader (Custom/SimpleLit), copied from a material the scenery uses
//   mirror -> a lit surface; the one real mirror is set up in mirrors.cpp
//   unlit  -> the particle shader as an opaque flat surface
//   glow   -> the game's bloom shader
#pragma once
#include <map>
#include <set>
#include <string>

#include "game/unity.hpp"

#include "UnityEngine/Material.hpp"
#include "UnityEngine/Shader.hpp"
#include "UnityEngine/Texture2D.hpp"

#include "core/loader.hpp"

namespace ce::game {

namespace shaders {
UnityEngine::Shader* find(std::initializer_list<const char*> names);
UnityEngine::Shader* unlit();
UnityEngine::Shader* glow();
void makeUnlit(UnityEngine::Material* material);
}  // namespace shaders

namespace litTemplate {
/// True once the game's scenery is loaded far enough to copy a lit material from.
bool available();
UnityEngine::Material* get();
}  // namespace litTemplate

class MaterialSet {
public:
    explicit MaterialSet(const LoadedEnvironment& env);
    ~MaterialSet() { dispose(); }
    MaterialSet(const MaterialSet&) = delete;
    MaterialSet& operator=(const MaterialSet&) = delete;

    UnityEngine::Material* get(const std::string& name) const;
    /// The glow material of lasers that could not be copied from the game.
    UnityEngine::Material* laserStandIn();
    /// The Custom/Mirror material of a "mirror" material, or null.
    UnityEngine::Material* getMirror(const std::string& name) const;
    /// True for a solid material that had to be drawn flat (no lit shader could be copied, or it has a texture).
    bool isFlatLit(const std::string& name) const { return flatLit_.count(name) > 0; }
    void dispose();

private:
    UnityEngine::Texture2D* textureOf(const MaterialDef& def) const;
    UnityEngine::Material* flat(const MaterialDef& def, UnityEngine::Shader* shader, bool unlit);
    Keep<UnityEngine::Material> laserStandIn_;
    UnityEngine::Material* lit(const MaterialDef& def);

    std::map<std::string, Keep<UnityEngine::Material>> materials_, mirrorMaterials_;
    std::map<std::string, Keep<UnityEngine::Texture2D>> textures_;
    std::vector<Keep<UnityEngine::Object>> owned_;
    std::set<std::string> flatLit_;
};

}  // namespace ce::game
