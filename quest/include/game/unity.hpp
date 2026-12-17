// Small helpers shared by the game-side code.
#pragma once
#include <string>
#include <string_view>
#include <vector>

#include "main.hpp"

#include "System/Type.hpp"
#include "UnityEngine/Color.hpp"
#include "UnityEngine/GameObject.hpp"
#include "UnityEngine/Object.hpp"
#include "UnityEngine/Resources.hpp"
#include "UnityEngine/Transform.hpp"
#include "UnityEngine/Vector2.hpp"
#include "UnityEngine/Vector3.hpp"

#include "core/values.hpp"

namespace ce::game {

// beatsaber-hook 9 renamed most of its helpers; these wrappers give both versions the same spelling.
#if CE_HOOK9
/// Keeps a Unity object reachable for the garbage collector, and reads as null once Unity destroyed it.
template <class T>
using Keep = safe_ptr<T*>;
/// Keeps any managed object reachable for the garbage collector.
template <class T>
using Hold = safe_ptr<T*>;
template <class W>
bool alive(const W& w) { return w.is_alive(); }
template <class To, class From>
To* tryCast(From* p) { return i2c::try_cast<To*>(p); }
#define CE_CS_TYPE_OF(T) (i2c::cs_type_of<T>())
#else
template <class T>
using Keep = SafePtrUnity<T>;
template <class T>
using Hold = SafePtr<T>;
template <class W>
bool alive(const W& w) { return w.isAlive(); }
template <class To, class From>
To* tryCast(From* p) {
    auto cast = il2cpp_utils::try_cast<To>(p);
    return cast ? *cast : nullptr;
}
#define CE_CS_TYPE_OF(T) csTypeOf(T)
#endif

/// Every loaded object of a type, including inactive ones and assets (Resources.FindObjectsOfTypeAll).
template <class T>
std::vector<T*> findAll() {
    std::vector<T*> found;
    auto all = UnityEngine::Resources::FindObjectsOfTypeAll(CE_CS_TYPE_OF(T*));
    if (!all) return found;
    found.reserve(all.size());
    for (auto item : all) {
        auto* object = reinterpret_cast<T*>(item.ptr());
        if (object && alive(item)) found.push_back(object);
    }
    return found;
}

inline UnityEngine::Vector3 toUnity(const Vec3& v) { return UnityEngine::Vector3(v.x, v.y, v.z); }
inline UnityEngine::Color toUnity(const Rgba& c) { return UnityEngine::Color(c.r, c.g, c.b, c.a); }
inline Rgba fromUnity(const UnityEngine::Color& c) { return Rgba(c.r, c.g, c.b, 1.f); }

/// The class name of a managed object, for matching components by name without referencing their types.
inline std::string classNameOf(Il2CppObject* object) {
    if (!object || !object->klass) return {};
    return object->klass->name ? object->klass->name : "";
}

/// Runs an action and logs, rather than propagates, anything it throws: a mod bug must never take the game down.
template <class F>
bool guarded(const char* what, F&& action) noexcept {
    try {
        action();
        return true;
    } catch (const std::exception& e) {
        PaperLogger.error("{} failed: {}", what, e.what());
    } catch (...) {
        PaperLogger.error("{} failed with an unknown error", what);
    }
    return false;
}

}  // namespace ce::game
