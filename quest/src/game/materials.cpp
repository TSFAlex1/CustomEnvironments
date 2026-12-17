#include "game/materials.hpp"

#include <cstring>

#include "game/mirrors.hpp"

#include "UnityEngine/ImageConversion.hpp"

namespace ce::game {

namespace {

// Unity enum values, written out so these helpers need no extra headers (they are stable across versions).
constexpr float kBlendZero = 0.f, kBlendOne = 1.f, kBlendOpAdd = 0.f, kZTestLessEqual = 4.f, kCullBack = 2.f, kCullOff = 0.f;
constexpr int kGeometryQueue = 2000;

std::string str(StringW s) { return s ? std::string(s) : std::string(); }

bool has(ArrayW<StringW> keywords, const char* name) {
    if (!keywords) return false;
    for (auto k : keywords) if (k && str(k) == name) return true;
    return false;
}

void setFloat(UnityEngine::Material* m, const char* name, float value) {
    if (m->HasProperty(StringW(name))) m->SetFloat(StringW(name), value);
}
void setColor(UnityEngine::Material* m, const char* name, const UnityEngine::Color& value) {
    if (m->HasProperty(StringW(name))) m->SetColor(StringW(name), value);
}

Keep<UnityEngine::Shader> gUnlit, gGlow;
Keep<UnityEngine::Material> gLit;

// A keyword set the game's own saber trail uses, so the variant is in every build.
const char* const kUnlitKeywords[] = {
    "MAIN_TEXTURE", "TEXTURE_COLOR", "ENABLE_TEXTURE_COLOR", "VERTEX_COLOR", "ENABLE_VERTEX_COLOR",
    "_VERTEXCHANNELS_RGBA", "_ALPHACHANNEL_ALPHA", "_CLIP_LOW_ALPHA", "_FOGTYPE_NONE", "_FOG_MASK_SOURCE_NONE",
    "_WHITEBOOSTTYPE_NONE", "_BILLBOARD_NONE", "_CURVE_VERTICES_NONE", "_CUSTOM_TIME_STANDARD", "_CUTOUTTYPE_NONE",
    "_DISSOLVE_GRID_NONE", "_DISSOLVE_SPACE_LOCAL", "_DISSOLVEAXIS_LOCALX", "_EROSION_SOURCE_EROSION",
    "_MASK2BLEND_MULTIPLY", "_MASKBLEND_MULTIPLY", "_OVERRIDE_FINAL_ALPHA_NONE", "_ROTATE_UV_NONE",
    "_SECONDARY_UVS_NONE", "_SPECTROGRAM_NONE", "DISTORTION_NONE", "DISTORTION_TARGET_MAIN",
};

// Features the plain lit template must not have switched on (exact keyword names).
const std::set<std::string> kAvoid = {
    "NORMAL_MAP", "DIFFUSE_TEXTURE", "PRIVATE_POINT_LIGHT", "INSTANCED_PRIVATE_POINT_LIGHT", "POINT_LIGHT_IS_LOCAL",
    "DISPLACEMENT_BIDIRECTIONAL", "DISPLACEMENT_SPATIAL", "EMISSION_MASK", "ENABLE_ANGLE_DISAPPEAR", "ENABLE_EMISSION_ANGLE_DISAPPEAR",
    "RIM_LIGHT", "ENABLE_RIM_LIGHT", "ENABLE_RIM_DIM", "ENABLE_INSTANCED_COLOR", "_ENABLE_INSTANCED_COLOR", "_ENABLE_Z_CUTOUT", "_CUTOUT_Z",
    "_SCROLL_UV", "_RIMLIGHT_LERP", "PRECISE_NORMAL", "USE_MONO_SCREEN_TEXTURE", "_USE_MONO_SCREEN_TEXTURE",
};

UnityEngine::Material* findLit(bool quiet) {
    if (gLit) return gLit.ptr();
    UnityEngine::Material* best = nullptr;
    size_t bestScore = SIZE_MAX;
    for (auto* m : findAll<UnityEngine::Material>()) {
        auto shader = m->get_shader();
        if (!shader || str(shader->get_name()) != "Custom/SimpleLit") continue;
        if (str(m->get_name()).rfind("CustomEnvironment", 0) == 0) continue;
        auto keywords = m->get_shaderKeywords();
        // DIFFUSE + SPECULAR: lit by the DirectionalLights. (The game has no variant that also reads a texture.)
        if (!has(keywords, "DIFFUSE") || !has(keywords, "SPECULAR") || !has(keywords, "LIGHT_FALLOFF")) continue;
        bool bad = false;
        for (auto k : keywords) if (k && kAvoid.count(str(k))) { bad = true; break; }
        if (bad) continue;
        size_t score = keywords.size();
        if (score < bestScore) { best = m; bestScore = score; }
    }
    if (!best) {
        if (!quiet) PaperLogger.warn("No plain Custom/SimpleLit material was found in the game to copy.");
        return nullptr;
    }
    if (!quiet) PaperLogger.info("Lit materials copy '{}' ({} keywords)", str(best->get_name()), bestScore);
    gLit = best;
    return best;
}

bool gWarnedNoLit = false;

}  // namespace

namespace shaders {

UnityEngine::Shader* find(std::initializer_list<const char*> names) {
    auto loaded = findAll<UnityEngine::Shader>();
    for (auto* name : names) {
        UnityEngine::Shader* shader = nullptr;
        for (auto* s : loaded) if (str(s->get_name()) == name) { shader = s; break; }
        if (!shader) shader = UnityEngine::Shader::Find(StringW(name)).ptr();
        if (shader && shader->get_isSupported()) return shader;
    }
    return nullptr;
}

UnityEngine::Shader* unlit() {
    if (!gUnlit) gUnlit = find({"Custom/CustomParticles", "Sprites/Default"});
    return gUnlit ? gUnlit.ptr() : nullptr;
}

UnityEngine::Shader* glow() {
    if (!gGlow) gGlow = find({"Custom/Glowing", "Sprites/Default"});
    return gGlow ? gGlow.ptr() : nullptr;
}

void makeUnlit(UnityEngine::Material* material) {
    constexpr size_t count = sizeof(kUnlitKeywords) / sizeof(kUnlitKeywords[0]);
    ArrayW<StringW> keywords(count);
    for (size_t i = 0; i < count; i++) keywords[i] = StringW(kUnlitKeywords[i]);
    material->set_shaderKeywords(keywords);
    // Replace the destination colour, and write zero into the alpha channel the bloom reads.
    material->SetFloat(StringW("_BlendSrcFactor"), kBlendOne);
    material->SetFloat(StringW("_BlendDstFactor"), kBlendZero);
    material->SetFloat(StringW("_BlendSrcFactorA"), kBlendZero);
    material->SetFloat(StringW("_BlendDstFactorA"), kBlendZero);
    material->SetFloat(StringW("_BlendOp"), kBlendOpAdd);
    material->SetFloat(StringW("_CustomZWrite"), 1.f);
    material->SetFloat(StringW("_ZTest"), kZTestLessEqual);
    material->SetFloat(StringW("_CullMode"), kCullBack);
    material->SetFloat(StringW("_UseMainTex"), 1.f);
    material->SetFloat(StringW("_EnableVertexColor"), 1.f);
    material->SetFloat(StringW("_Intensity"), 1.f);
    material->SetFloat(StringW("_BloomMultiplier"), 0.f);
    material->set_renderQueue(kGeometryQueue);
}

}  // namespace shaders

namespace litTemplate {
bool available() { return findLit(true) != nullptr; }
UnityEngine::Material* get() { return findLit(false); }
}  // namespace litTemplate

MaterialSet::MaterialSet(const LoadedEnvironment& env) {
    for (auto& [name, bytes] : env.textures) {
        auto* texture = UnityEngine::Texture2D::New_ctor(2, 2);
        texture->set_name(StringW(name));
        owned_.emplace_back(texture);
        ArrayW<uint8_t> data(bytes.size());
        if (!bytes.empty()) std::memcpy(data.begin(), bytes.data(), bytes.size());
#if CE_HOOK9
        // The Unity 6 build only has the span overload with the extra flag; the plain one keeps the texture readable.
        const bool decoded = UnityEngine::ImageConversion::LoadImage(texture, data);
#else
        const bool decoded = UnityEngine::ImageConversion::LoadImage(texture, data, true);
#endif
        if (decoded) textures_[name] = texture;
        else PaperLogger.warn("Could not decode the texture {}", name);
    }

    for (auto& [name, def] : env.definition->materials) {
        UnityEngine::Material* material = nullptr;
        switch (def.kind) {
            case MaterialKind::Glow: material = flat(def, shaders::glow(), false); break;
            case MaterialKind::Unlit: material = flat(def, shaders::unlit(), true); break;
            case MaterialKind::Mirror: {
                material = lit(def);
                if (auto* mirror = mirrors::createMaterial(def)) {
                    owned_.emplace_back(mirror);
                    mirrorMaterials_[def.name] = mirror;
                }
                break;
            }
            default: material = lit(def); break;
        }
        if (material->get_shader().ptr() == shaders::unlit() && def.isLit()) flatLit_.insert(def.name);
        owned_.emplace_back(material);
        materials_[def.name] = material;
    }
}

UnityEngine::Texture2D* MaterialSet::textureOf(const MaterialDef& def) const {
    if (def.texture.empty()) return nullptr;
    auto it = textures_.find(def.texture);
    return it != textures_.end() && it->second ? it->second.ptr() : nullptr;
}

UnityEngine::Material* MaterialSet::flat(const MaterialDef& def, UnityEngine::Shader* shader, bool unlit) {
    if (!shader) throw std::runtime_error("No usable shader was found in the game");
    auto* material = UnityEngine::Material::New_ctor(shader);
    material->set_name(StringW("CustomEnvironment " + def.name));
    material->set_enableInstancing(true);
    if (unlit) {
        shaders::makeUnlit(material);
        auto* texture = textureOf(def);
        material->SetTexture(StringW("_MainTex"), texture ? texture : UnityEngine::Texture2D::get_whiteTexture().ptr());
    }
    return material;
}

UnityEngine::Material* MaterialSet::lit(const MaterialDef& def) {
    auto* texture = textureOf(def);
    auto* source = texture ? nullptr : litTemplate::get();
    if (!source) {
        if (!texture && !gWarnedNoLit) { gWarnedNoLit = true; PaperLogger.warn("Lit materials fall back to flat colours."); }
        return flat(def, shaders::unlit(), true);
    }
    auto* material = UnityEngine::Material::New_ctor(source);
    material->set_name(StringW("CustomEnvironment " + def.name));
    material->set_enableInstancing(true);
    material->set_renderQueue(kGeometryQueue);
    setColor(material, "_Color", UnityEngine::Color(1, 1, 1, 0));
    setFloat(material, "_Metallic", def.metallic);
    setFloat(material, "_Smoothness", def.smoothness);
    if (!def.specular) setFloat(material, "_SpecularIntensity", 0.f);
    setFloat(material, "_Cull", def.doubleSided ? kCullOff : kCullBack);
    setFloat(material, "_EmissionStrength", 1.f);
    // The game's fog is driven by the environment that is hidden, so it would only dim these.
    setFloat(material, "_FogScale", 0.f);
    setFloat(material, "_FogHeightScale", 0.f);
    return material;
}

UnityEngine::Material* MaterialSet::get(const std::string& name) const {
    auto it = materials_.find(name);
    return it != materials_.end() && it->second ? it->second.ptr() : nullptr;
}

UnityEngine::Material* MaterialSet::laserStandIn() {
    if (!laserStandIn_) {
        MaterialDef def;
        def.name = "_laser";
        def.kind = MaterialKind::Glow;
        laserStandIn_ = flat(def, shaders::glow(), false);
        owned_.emplace_back(laserStandIn_.ptr());
    }
    return laserStandIn_.ptr();
}

UnityEngine::Material* MaterialSet::getMirror(const std::string& name) const {
    auto it = mirrorMaterials_.find(name);
    return it != mirrorMaterials_.end() && it->second ? it->second.ptr() : nullptr;
}

void MaterialSet::dispose() {
    for (auto& o : owned_) if (o) UnityEngine::Object::Destroy(o.ptr());
    owned_.clear();
    materials_.clear();
    mirrorMaterials_.clear();
    textures_.clear();
}

}  // namespace ce::game
