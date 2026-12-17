#include "core/animator.hpp"

#include <algorithm>
#include <cmath>
#include <limits>
#include <optional>
#include <set>

namespace ce {

namespace {

/// A value that eases from one point to the next; a later segment interrupts an earlier one.
class Track {
public:
    explicit Track(Vec3 initial) : initial_(initial) {}

    Vec3 target() const { return segments_.empty() ? initial_ : segments_.back().to; }

    void add(float start, float duration, Vec3 to, Ease ease, std::optional<Vec3> from = std::nullopt) {
        Vec3 begin = from ? *from : at(start);
        segments_.push_back({start, duration, begin, to, ease});
    }

    Vec3 at(float time) const {
        int lo = 0, hi = (int)segments_.size() - 1, found = -1;
        while (lo <= hi) {
            int mid = (lo + hi) / 2;
            if (segments_[mid].start <= time) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (found < 0) return initial_;
        auto& s = segments_[found];
        if (s.duration <= 0 || time >= s.start + s.duration) return s.to;
        return Vec3::lerp(s.from, s.to, s.ease((time - s.start) / s.duration));
    }

private:
    struct Segment { float start, duration; Vec3 from, to; Ease ease; };
    std::vector<Segment> segments_;
    Vec3 initial_;
};

/// An angle driven by a speed: total = everything turned so far.
class SpinTrack {
public:
    void add(float start, float end, Vec3 speed, bool reset) {
        Vec3 basis = reset ? Vec3() : at(start);
        segments_.push_back({start, end, basis, speed});
    }

    Vec3 at(float time) const {
        int lo = 0, hi = (int)segments_.size() - 1, found = -1;
        while (lo <= hi) {
            int mid = (lo + hi) / 2;
            if (segments_[mid].start <= time) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (found < 0) return Vec3();
        auto& s = segments_[found];
        Vec3 v = s.base + s.speed * (std::min(time, s.end) - s.start);
        return Vec3(std::fmod(v.x, 360.f), std::fmod(v.y, 360.f), std::fmod(v.z, 360.f));
    }

private:
    struct Segment { float start, end; Vec3 base, speed; };
    std::vector<Segment> segments_;
};

class ColorOverride {
public:
    void add(float start, float duration, const std::optional<ColorRef>& from, const std::optional<ColorRef>& to, Ease ease, const Palette& palette) {
        auto [current, weight] = at(start, palette, false);
        bool active = weight > 0;
        ColorRef target = to ? *to : ColorRef::fromRgba(current);
        ColorRef begin = from ? *from : (active ? ColorRef::fromRgba(current) : target);
        segments_.push_back({start, duration, begin, target, from ? 1.f : weight, to ? 1.f : 0.f, ease});
    }

    std::pair<Rgba, float> at(float time, const Palette& palette, bool boost) const {
        int lo = 0, hi = (int)segments_.size() - 1, found = -1;
        while (lo <= hi) {
            int mid = (lo + hi) / 2;
            if (segments_[mid].start <= time) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (found < 0) return {Rgba::black(), 0.f};
        auto& s = segments_[found];
        float p = s.duration <= 0 || time >= s.start + s.duration ? 1.f : s.ease((time - s.start) / s.duration);
        return {Rgba::lerp(s.from.resolve(palette, boost), s.to.resolve(palette, boost), p), s.weightFrom + (s.weightTo - s.weightFrom) * p};
    }

private:
    struct Segment { float start, duration; ColorRef from, to; float weightFrom, weightTo; Ease ease; };
    std::vector<Segment> segments_;
};

struct ReactionTracks {
    ReactionMode mode;
    Track move{Vec3()}, rotate{Vec3()}, scale{Vec3()};
    SpinTrack spin;
};

struct NodeTracks {
    std::unique_ptr<Track> position, rotation, scale, intensity;
    std::unique_ptr<SpinTrack> spin;
    std::unique_ptr<ColorOverride> color;
    std::vector<std::pair<float, bool>> visibility;
    bool hasVisibility = false;
    std::vector<ReactionTracks> reactions;
};

struct Timed { float time = 0, duration = 0; const MovementEvent* event = nullptr; int order = 0; float beat = 0; };

}  // namespace

struct Animator::Impl {
    const EnvironmentDefinition& def;
    SceneModel& scene;
    const SongEvents& song;
    Palette palette;
    std::vector<NodeTracks> tracks;
    std::vector<MovementEvent> ownedEvents;   // keeps looped copies alive

    Impl(const EnvironmentDefinition& d, SceneModel& s, const SongEvents& so, const Palette& p) : def(d), scene(s), song(so), palette(p) {
        tracks.resize(scene.nodes.size());
    }

    // ---- movement events ----

    static void vector(std::unique_ptr<Track>& track, Vec3 initial, const MovementEvent& e, float start, float duration, bool multiply) {
        if (!track) track = std::make_unique<Track>(initial);
        std::optional<Vec3> from = e.from;
        Vec3 to;
        if (e.to) to = *e.to;
        else {
            Vec3 basis = from ? *from : track->at(start);
            to = multiply ? Vec3::scale(basis, *e.by) : basis + *e.by;
        }
        track->add(start, duration, to, e.ease, from);
    }

    void buildMovement(const std::vector<MovementEvent>& mapEvents) {
        std::vector<Timed> all;
        int order = 0;
        auto add = [&](const MovementEvent& e, float beatOffset) {
            if ((int)all.size() >= limits::kMaxEvents) return;
            float beat = e.beat + beatOffset;
            float time = song.clock.timeOfBeat(beat);
            all.push_back({time, song.clock.timeOfBeat(beat + e.duration) - time, &e, order++, beat});
        };

        if (def.eventLoopBeats > 0 && !def.events.empty()) {
            float end = song.clock.beatAtTime(song.length);
            std::vector<const MovementEvent*> loop;
            for (auto& e : def.events) if (e.beat < def.eventLoopBeats) loop.push_back(&e);
            for (float offset = 0; offset <= end && (int)all.size() < limits::kMaxEvents && !loop.empty(); offset += def.eventLoopBeats)
                for (auto* e : loop) add(*e, offset);
        } else for (auto& e : def.events) add(e, 0);
        for (auto& e : mapEvents) add(e, 0);

        // Expand targets and stagger, then apply in time order per instance.
        std::vector<std::vector<Timed>> perNode(scene.nodes.size());
        int total = 0;
        std::vector<std::vector<int>> children(scene.nodes.size());
        for (auto& n : scene.nodes) if (n.parent >= 0) children[n.parent].push_back(n.index);

        for (auto& timed : all) {
            int index = 0;
            std::set<int> seen;
            for (auto* node : scene.match(timed.event->target)) {
                float time = song.clock.timeOfBeat(timed.beat + timed.event->staggerBeats * index);
                Timed shifted = timed;
                shifted.time = time;
                index++;

                // Colour and intensity also reach everything inside a group.
                std::vector<const SceneNode*> stack{node};
                bool inherit = timed.event->type == MoveType::Color || timed.event->type == MoveType::Intensity || timed.event->type == MoveType::Reset;
                while (!stack.empty()) {
                    auto* n = stack.back();
                    stack.pop_back();
                    if (seen.insert(n->index).second && total < limits::kMaxEvents * 10) {
                        Timed copy = shifted;
                        if (n != node && timed.event->type == MoveType::Reset) copy.order = -copy.order - 1;   // colour only, see below
                        perNode[n->index].push_back(copy);
                        total++;
                    }
                    if (inherit) for (int c : children[n->index]) stack.push_back(&scene.nodes[c]);
                }
            }
        }

        for (size_t i = 0; i < perNode.size(); i++) {
            if (perNode[i].empty()) continue;
            auto& node = scene.nodes[i];
            auto& t = tracks[i];
            std::stable_sort(perNode[i].begin(), perNode[i].end(), [](const Timed& a, const Timed& b) {
                if (a.time != b.time) return a.time < b.time;
                return (a.order < 0 ? -a.order - 1 : a.order) < (b.order < 0 ? -b.order - 1 : b.order);
            });
            for (auto& timed : perNode[i]) {
                auto& e = *timed.event;
                float start = timed.time, duration = timed.duration;
                switch (e.type) {
                    case MoveType::Move: vector(t.position, node.position, e, start, duration, false); break;
                    case MoveType::Rotate: vector(t.rotation, node.rotation, e, start, duration, false); break;
                    case MoveType::Scale: vector(t.scale, node.scale, e, start, duration, true); break;
                    case MoveType::Spin: {
                        // "to"/"by" are degrees per beat for the length of the event.
                        Vec3 speed = e.to ? *e.to : *e.by;
                        if (duration > 0 && e.duration > 0) {
                            if (!t.spin) t.spin = std::make_unique<SpinTrack>();
                            t.spin->add(start, start + duration, speed * (e.duration / duration), false);
                        }
                        break;
                    }
                    case MoveType::Color:
                        if (!t.color) t.color = std::make_unique<ColorOverride>();
                        t.color->add(start, duration, e.colorFrom, e.colorTo, e.ease, palette);
                        break;
                    case MoveType::Intensity:
                        if (!t.intensity) t.intensity = std::make_unique<Track>(Vec3::one());
                        t.intensity->add(start, duration, Vec3(std::max(0.f, *e.valueTo), 0, 0), e.ease,
                                         e.valueFrom ? std::optional<Vec3>(Vec3(std::max(0.f, *e.valueFrom), 0, 0)) : std::nullopt);
                        break;
                    case MoveType::Visibility:
                        t.hasVisibility = true;
                        t.visibility.push_back({start, e.visible});
                        break;
                    case MoveType::Reset: {
                        bool colorOnly = timed.order < 0;
                        if (t.color) t.color->add(start, duration, std::nullopt, std::nullopt, e.ease, palette);
                        if (t.intensity) t.intensity->add(start, duration, Vec3::one(), e.ease);
                        if (colorOnly) break;
                        if (t.position) t.position->add(start, duration, node.position, e.ease);
                        if (t.rotation) t.rotation->add(start, duration, node.rotation, e.ease);
                        if (t.scale) t.scale->add(start, duration, node.scale, e.ease);
                        if (t.spin) t.spin->add(start, start, Vec3(), true);
                        if (t.hasVisibility) t.visibility.push_back({start, node.def->visible});
                        break;
                    }
                }
            }
        }
    }

    // ---- reactions to vanilla events ----

    std::vector<BasicEvent> triggerTimes(const Trigger& trigger) const {
        std::vector<BasicEvent> result;
        if (trigger.everyBeats > 0) {
            float end = song.clock.beatAtTime(song.length);
            int n = 0;
            for (float beat = 0; beat <= end && n < limits::kMaxEvents; beat += trigger.everyBeats, n++)
                result.push_back({song.clock.timeOfBeat(beat), 1, 1.f});
            return result;
        }
        if (trigger.boost) {
            for (auto& b : song.boosts) result.push_back({b.time, b.on ? 1 : 0, 1.f});
            return result;
        }
        auto it = song.basic.find(trigger.eventType);
        if (it == song.basic.end()) return result;
        for (auto& e : it->second) {
            // For light channels "off" is not a hit. Ring and speed events carry any value.
            if (trigger.eventType <= 4 && e.value == 0) continue;
            result.push_back(e);
        }
        return result;
    }

    void buildReactions() {
        int budget = 2000000;
        for (auto& node : scene.nodes) {
            for (auto& r : node.def->reactions) {
                ReactionTracks tr;
                tr.mode = r.mode;
                int i = node.inheritedIndex;
                Vec3 deltaMove = r.move + r.perIndexMove * (float)i;
                Vec3 deltaRotate = r.rotate + r.perIndexRotate * (float)i;
                Vec3 deltaScale = r.scale - Vec3::one();
                float offset = r.staggerSeconds * i;
                bool on = false;

                for (auto& e : triggerTimes(r.on)) {
                    if (--budget < 0) break;
                    float time = e.time + offset;
                    switch (r.mode) {
                        case ReactionMode::Step:
                            tr.move.add(time, r.durationSeconds, tr.move.target() + deltaMove, r.ease);
                            tr.rotate.add(time, r.durationSeconds, tr.rotate.target() + deltaRotate, r.ease);
                            tr.scale.add(time, r.durationSeconds, tr.scale.target() + deltaScale, r.ease);
                            break;
                        case ReactionMode::Toggle:
                            on = r.on.boost ? e.value != 0 : !on;
                            tr.move.add(time, r.durationSeconds, on ? deltaMove : Vec3(), r.ease);
                            tr.rotate.add(time, r.durationSeconds, on ? deltaRotate : Vec3(), r.ease);
                            tr.scale.add(time, r.durationSeconds, on ? deltaScale : Vec3(), r.ease);
                            break;
                        case ReactionMode::Pulse:
                            tr.move.add(time, r.durationSeconds, Vec3(), r.ease, deltaMove);
                            tr.rotate.add(time, r.durationSeconds, Vec3(), r.ease, deltaRotate);
                            tr.scale.add(time, r.durationSeconds, Vec3(), r.ease, deltaScale);
                            break;
                        case ReactionMode::Spin:
                            // degrees per second for each unit of the event's value; 0 stops and resets.
                            tr.spin.add(time, std::numeric_limits<float>::max(), deltaRotate * (float)e.value, e.value == 0);
                            break;
                    }
                }
                tracks[node.index].reactions.push_back(std::move(tr));
            }
        }
    }

    // ---- evaluation ----

    void shade(const SceneNode& node, const NodeTracks& t, float time, bool boost, NodeState& s) const {
        auto* d = node.def;
        if (d->type == ShapeType::Group) return;
        const MaterialDef* material = nullptr;
        if (!d->material.empty()) {
            auto it = def.materials.find(d->material);
            if (it != def.materials.end()) material = &it->second;
        }

        if (d->light) {
            auto& light = *d->light;
            float at = time - light.delayPerIndexSeconds * node.inheritedIndex;
            LightSample sample;
            bool found = light.groupId >= 0
                ? song.trySampleGroup(light.groupId, light.element >= 0 ? light.element : node.inheritedIndex, at, palette, sample)
                : song.trySampleBasic(light.eventType, at, palette, sample);
            if (found) { s.color = sample.color; s.intensity = sample.intensity * light.intensity; }
            else { s.color = light.idleColor.resolve(palette, boost); s.intensity = light.idleIntensity; }
        } else if (d->type == ShapeType::DirectionalLight || d->type == ShapeType::Laser) {
            s.color = d->color.resolve(palette, boost);
            s.intensity = d->intensity;
        } else {
            s.color = material ? material->color.resolve(palette, boost) : Rgba::white();
            s.intensity = 1;
        }

        if (t.color) {
            auto [color, weight] = t.color->at(time, palette, boost);
            if (weight > 0) {
                s.color = Rgba::lerp(s.color, color, weight);
                // A forced colour is visible even while the lights are off.
                if (d->light) s.intensity += (d->light->intensity - s.intensity) * weight;
            }
        }
        if (t.intensity) s.intensity *= t.intensity->at(time).x;
    }
};

Animator::Animator(const EnvironmentDefinition& def, SceneModel& scene, const SongEvents& song, const Palette& palette,
                   const std::vector<MovementEvent>& mapEvents)
    : impl_(std::make_unique<Impl>(def, scene, song, palette)) {
    impl_->buildMovement(mapEvents);
    impl_->buildReactions();
}

Animator::~Animator() = default;

void Animator::evaluate(float time, std::vector<NodeState>& states) const {
    auto& m = *impl_;
    bool boost = m.song.boostAt(time);
    for (size_t i = 0; i < m.scene.nodes.size(); i++) {
        auto& node = m.scene.nodes[i];
        auto& t = m.tracks[i];
        NodeState s;
        s.position = t.position ? t.position->at(time) : node.position;
        s.rotation = t.rotation ? t.rotation->at(time) : node.rotation;
        s.scale = t.scale ? t.scale->at(time) : node.scale;
        s.visible = node.def->visible;
        if (t.spin) s.rotation += t.spin->at(time);
        if (t.hasVisibility)
            for (auto& v : t.visibility)
                if (v.first <= time) s.visible = v.second;

        if (!t.reactions.empty()) {
            Vec3 factor = Vec3::one();
            for (auto& r : t.reactions) {
                if (r.mode == ReactionMode::Spin) { s.rotation += r.spin.at(time); continue; }
                s.position += r.move.at(time);
                s.rotation += r.rotate.at(time);
                factor += r.scale.at(time);
            }
            s.scale = Vec3::scale(s.scale, factor);
        }
        m.shade(node, t, time, boost, s);
        states[i] = s;
    }
}

}  // namespace ce
