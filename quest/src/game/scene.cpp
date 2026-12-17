#include "game/scene.hpp"

#include <cmath>
#include <map>

#include "game/mirrors.hpp"

#include "GlobalNamespace/DirectionalLight.hpp"
#include "UnityEngine/LayerMask.hpp"
#include "UnityEngine/MeshFilter.hpp"
#include "UnityEngine/MeshRenderer.hpp"
#include "UnityEngine/Rendering/IndexFormat.hpp"
#include "UnityEngine/Rendering/ShadowCastingMode.hpp"
#include "UnityEngine/Shader.hpp"

namespace ce::game {

namespace layers {
int forKind(MaterialKind kind) {
    // The mirror only reflects some layers and the bloom pass treats the neon layer specially, so custom
    // objects sit where vanilla objects of the same kind sit.
    static const int neon = [] { int l = UnityEngine::LayerMask::NameToLayer(StringW("NeonLight")); return l >= 0 ? l : 13; }();
    static const int scenery = [] { int l = UnityEngine::LayerMask::NameToLayer(StringW("Environment")); return l >= 0 ? l : 14; }();
    return kind == MaterialKind::Glow ? neon : scenery;
}
}  // namespace layers

namespace {
int colorId() { static const int id = UnityEngine::Shader::PropertyToID(StringW("_Color")); return id; }
int tintId() { static const int id = UnityEngine::Shader::PropertyToID(StringW("_TintColor")); return id; }
int emissionId() { static const int id = UnityEngine::Shader::PropertyToID(StringW("_EmissionColor")); return id; }

bool same(const Vec3& a, const Vec3& b) { return a.x == b.x && a.y == b.y && a.z == b.z; }
float clamp01(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
float peak(const Rgba& c) { return std::max(c.r, std::max(c.g, c.b)); }
}  // namespace

SceneBuilder::SceneBuilder(std::shared_ptr<LoadedEnvironment> env) : env_(std::move(env)) {
    model_ = std::make_unique<SceneModel>(*env_->definition);
    materials_ = std::make_unique<MaterialSet>(*env_);
    block_ = UnityEngine::MaterialPropertyBlock::New_ctor();
    root_ = UnityEngine::GameObject::New_ctor(StringW(kRootName));

    const size_t count = model_->nodes.size();
    transforms_.resize(count);
    renderers_.resize(count);
    lights_.resize(count);
    lasers_.resize(count);
    states_.resize(count);
    applied_.resize(count);
    painted_.assign(count, 0);
    flat_.assign(count, 0);

    try {
        std::map<const ObjectDef*, UnityEngine::Mesh*> shared;
        LaserSource beams;
        for (auto& node : model_->nodes) {
            const ObjectDef& def = *node.def;
            auto* go = UnityEngine::GameObject::New_ctor(StringW(node.path));
            auto* transform = go->get_transform().ptr();
            transform->SetParent(node.parent < 0 ? root_->get_transform().ptr() : transforms_[node.parent].ptr(), false);
            transforms_[node.index] = transform;
            if (def.type == ShapeType::Group) continue;

            if (def.type == ShapeType::DirectionalLight) {
                auto* light = go->AddComponent<GlobalNamespace::DirectionalLight*>();
                light->radius = def.radius;
                light->intensity = 0;
                lights_[node.index] = light;
                continue;
            }

            const bool isLaser = def.type == ShapeType::Laser;
            if (isLaser) {
                lasers_[node.index] = beams.create(transform, def.length, def.width, def.fog);
                if (lasers_[node.index]) continue;
            }

            auto found = shared.find(&def);
            UnityEngine::Mesh* mesh = found != shared.end() ? found->second : (shared[&def] = createMesh(def));
            go->AddComponent<UnityEngine::MeshFilter*>()->set_sharedMesh(mesh);
            auto* renderer = go->AddComponent<UnityEngine::MeshRenderer*>();
            renderer->set_sharedMaterial(isLaser ? materials_->laserStandIn() : materials_->get(def.material));
            renderer->set_shadowCastingMode(UnityEngine::Rendering::ShadowCastingMode::Off);
            renderer->set_receiveShadows(false);
            renderers_[node.index] = renderer;

            auto material = env_->definition->materials.find(def.material);
            const MaterialDef* kind = material == env_->definition->materials.end() ? nullptr : &material->second;
            go->set_layer(layers::forKind(kind ? kind->kind : (isLaser ? MaterialKind::Glow : MaterialKind::Unlit)));
            if (kind && materials_->isFlatLit(kind->name)) { flat_[node.index] = 1; flatNodes_.push_back(node.index); }
            if (!mirrorPlane_ && kind && kind->kind == MaterialKind::Mirror
                && mirrors::attach(go, renderer, materials_->getMirror(kind->name), materials_->get(kind->name)))
                mirrorPlane_ = transform;
        }
    } catch (...) {
        dispose();
        throw;
    }
}

void SceneBuilder::start(const SongEvents& song, const Palette& palette, const std::vector<MovementEvent>& mapEvents, float time) {
    palette_ = palette;
    animator_ = std::make_unique<Animator>(*env_->definition, *model_, song, palette, mapEvents);
    std::fill(painted_.begin(), painted_.end(), 0);
    started_ = true;
    update(time);
}

UnityEngine::Mesh* SceneBuilder::createMesh(const ObjectDef& def) {
    MeshData built;
    const MeshData* data = &built;
    if (def.type == ShapeType::Mesh) {
        auto it = env_->meshes.find(def.mesh);
        if (it == env_->meshes.end()) throw std::runtime_error("The mesh " + def.mesh + " is missing");
        data = &it->second;
    } else {
        built = MeshData::build(def);
    }
    auto material = env_->definition->materials.find(def.material);
    const MaterialDef* m = material == env_->definition->materials.end() ? nullptr : &material->second;
    const float shading = m && m->kind == MaterialKind::Unlit ? m->shading : 0.f;
    const float tilingX = m ? m->tilingX : 1.f, tilingY = m ? m->tilingY : 1.f;

    const int n = data->vertexCount();
    ArrayW<UnityEngine::Vector3> vertices(n), normals(n);
    ArrayW<UnityEngine::Vector2> uvs(n);
    ArrayW<UnityEngine::Color> colors(n);
    // Fake lighting baked into the vertices, so solid shapes read as solid.
    const Vec3 raw(0.35f, 0.85f, -0.4f);
    const float len = std::sqrt(raw.x * raw.x + raw.y * raw.y + raw.z * raw.z);
    const Vec3 light(raw.x / len, raw.y / len, raw.z / len);
    for (int i = 0; i < n; i++) {
        const Vec3& p = data->positions[i];
        const Vec3& nm = data->normals[i];
        vertices[i] = UnityEngine::Vector3(p.x, p.y, p.z);
        normals[i] = UnityEngine::Vector3(nm.x, nm.y, nm.z);
        // Tiling is baked into the mesh: each object has one material, and not every shader reads a scale.
        uvs[i] = UnityEngine::Vector2(data->uvs[i * 2] * tilingX, data->uvs[i * 2 + 1] * tilingY);
        float dot = nm.x * light.x + nm.y * light.y + nm.z * light.z;
        float lit = 1.f - shading * (1.f - clamp01(dot * 0.5f + 0.5f));
        colors[i] = UnityEngine::Color(lit, lit, lit, 1.f);
    }
    ArrayW<int32_t> triangles(data->triangles.size());
    for (size_t i = 0; i < data->triangles.size(); i++) triangles[i] = data->triangles[i];

    auto* mesh = UnityEngine::Mesh::New_ctor();
    mesh->set_name(StringW(kRootName));
    if (n > 65000) mesh->set_indexFormat(UnityEngine::Rendering::IndexFormat::UInt32);
    mesh->set_vertices(vertices);
    mesh->set_normals(normals);
    mesh->set_uv(uvs);
    mesh->set_colors(colors);
    mesh->set_triangles(triangles);
    mesh->RecalculateBounds();
    meshes_.emplace_back(mesh);
    return mesh;
}

void SceneBuilder::update(float time) {
    if (!started_ || !animator_) return;
    animator_->evaluate(time, states_);

    bool tintChanged = false;
    if (!flatNodes_.empty()) {
        // Flat-lit surfaces cannot use the game's lights, so they take the sum of the lights' colours.
        float r = 0.3f, g = 0.3f, b = 0.3f;
        for (size_t i = 0; i < lights_.size(); i++) {
            if (!lights_[i] || !states_[i].visible) continue;
            float k = std::max(0.f, states_[i].intensity) * 0.5f;
            r += states_[i].color.r * k; g += states_[i].color.g * k; b += states_[i].color.b * k;
        }
        Rgba tint(std::min(r, 1.6f), std::min(g, 1.6f), std::min(b, 1.6f), 1.f);
        tintChanged = std::fabs(tint.r - lightTint_.r) + std::fabs(tint.g - lightTint_.g) + std::fabs(tint.b - lightTint_.b) > 0.015f;
        if (tintChanged) lightTint_ = tint;
    }

    for (size_t i = 0; i < states_.size(); i++) {
        const NodeState& s = states_[i];
        const NodeState& old = applied_[i];
        const bool first = !painted_[i];
        auto* t = transforms_[i].ptr();
        if (!t) continue;

        if (first || !same(s.position, old.position)) t->set_localPosition(toUnity(s.position));
        if (first || !same(s.rotation, old.rotation)) t->set_localEulerAngles(toUnity(s.rotation));
        if (first || !same(s.scale, old.scale)) t->set_localScale(toUnity(s.scale));
        if (first || s.visible != old.visible) t->get_gameObject()->SetActive(s.visible);

        const bool colorChanged = s.color.r != old.color.r || s.color.g != old.color.g || s.color.b != old.color.b;
        if (lights_[i] && (first || s.intensity != old.intensity || colorChanged)) {
            auto* lamp = reinterpret_cast<GlobalNamespace::DirectionalLight*>(lights_[i].ptr());
            // The game's own lights keep the strongest channel in alpha.
            lamp->color = UnityEngine::Color(s.color.r, s.color.g, s.color.b, clamp01(peak(s.color)));
            lamp->intensity = std::max(0.f, s.intensity);
        }

        if (lasers_[i] && (first || s.intensity != old.intensity || colorChanged || s.color.a != old.color.a))
            lasers_[i]->set(s.color, std::max(0.f, s.intensity) * s.color.a);

        if (renderers_[i] && (first || (tintChanged && flat_[i]) || s.intensity != old.intensity || colorChanged || s.color.a != old.color.a))
            paint((int)i, s);

        applied_[i] = s;
        painted_[i] = 1;
    }
}

void SceneBuilder::paint(int index, const NodeState& s) {
    const ObjectDef& def = *model_->nodes[index].def;
    auto found = env_->definition->materials.find(def.material);
    const MaterialDef* material = found == env_->definition->materials.end() ? nullptr : &found->second;
    const MaterialKind kind = material ? material->kind : (def.type == ShapeType::Laser ? MaterialKind::Glow : MaterialKind::Unlit);
    auto* renderer = renderers_[index].ptr();
    auto* block = block_.ptr();
    const float intensity = std::max(0.f, s.intensity) * s.color.a;
    block->Clear();

    switch (kind) {
        case MaterialKind::Glow:
            // The game's bloom reads the alpha channel; a glow object that is off is invisible, like a vanilla laser.
            block->SetColor(colorId(), UnityEngine::Color(s.color.r * intensity, s.color.g * intensity, s.color.b * intensity,
                                                           clamp01(intensity) * (material ? material->glow : 1.f)));
            renderer->set_enabled(intensity > 0.001f);
            break;

        case MaterialKind::Solid:
        case MaterialKind::Mirror:
            if (flat_[index]) {
                const Rgba e = material->emission > 0 ? material->emissionColor.resolve(palette_, false) : Rgba(0, 0, 0);
                const bool lamp = def.light.has_value();
                block->SetColor(colorId(), UnityEngine::Color(
                    s.color.r * intensity * (lamp ? 1.f : lightTint_.r) + e.r * material->emission,
                    s.color.g * intensity * (lamp ? 1.f : lightTint_.g) + e.g * material->emission,
                    s.color.b * intensity * (lamp ? 1.f : lightTint_.b) + e.b * material->emission, 1.f));
                renderer->set_enabled(true);
            } else {
                UnityEngine::Color color, emission(0, 0, 0, 1);
                if (def.light) {
                    // A lamp on a lit surface: the surface stays lit by the scene and glows with the channel.
                    const float strength = material->emission > 0 ? material->emission : 1.f;
                    emission = UnityEngine::Color(s.color.r * intensity * strength, s.color.g * intensity * strength, s.color.b * intensity * strength, 1.f);
                    color = UnityEngine::Color(s.color.r * 0.25f, s.color.g * 0.25f, s.color.b * 0.25f, 0.f);
                } else {
                    color = UnityEngine::Color(s.color.r * intensity, s.color.g * intensity, s.color.b * intensity, 0.f);
                    if (material->emission > 0) {
                        const Rgba e = material->emissionColor.resolve(palette_, false);
                        emission = UnityEngine::Color(e.r * material->emission, e.g * material->emission, e.b * material->emission, 1.f);
                    }
                }
                block->SetColor(colorId(), color);
                block->SetColor(tintId(), UnityEngine::Color(s.color.r * intensity, s.color.g * intensity, s.color.b * intensity, 1.f));
                block->SetColor(emissionId(), emission);
                renderer->set_enabled(true);
            }
            break;

        default:
            block->SetColor(colorId(), UnityEngine::Color(s.color.r * intensity, s.color.g * intensity, s.color.b * intensity, 1.f));
            renderer->set_enabled(true);
            break;
    }
    renderer->SetPropertyBlock(block);
}

void SceneBuilder::dispose() {
    started_ = false;
    animator_.reset();
    if (root_) UnityEngine::Object::Destroy(root_.ptr());
    root_ = nullptr;
    for (auto& mesh : meshes_) if (mesh) UnityEngine::Object::Destroy(mesh.ptr());
    meshes_.clear();
    transforms_.clear();
    renderers_.clear();
    lights_.clear();
    lasers_.clear();
    mirrorPlane_ = nullptr;
    materials_.reset();
}

}  // namespace ce::game
