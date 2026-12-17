#include "core/song.hpp"

#include <algorithm>
#include <cmath>

namespace ce {

void BeatClock::addChange(float time, float bpm) {
    if (bpm <= 0) return;
    size_t i = times_.size() - 1;
    if (time <= times_[i]) {
        if (times_.size() == 1 && time <= 0) bpms_[0] = bpm; else bpms_[i] = bpm;
        return;
    }
    beats_.push_back(beats_[i] + (time - times_[i]) * bpms_[i] / 60.f);
    times_.push_back(time);
    bpms_.push_back(bpm);
}

float BeatClock::timeOfBeat(float beat) const {
    size_t i = times_.size() - 1;
    while (i > 0 && beats_[i] > beat) i--;
    return times_[i] + (beat - beats_[i]) * 60.f / bpms_[i];
}

float BeatClock::beatAtTime(float time) const {
    size_t i = times_.size() - 1;
    while (i > 0 && times_[i] > time) i--;
    return beats_[i] + (time - times_[i]) * bpms_[i] / 60.f;
}

void SongEvents::addBasic(int type, float time, int value, float floatValue) {
    basic[type].push_back({time, value, floatValue});
}

void SongEvents::addGroup(int group, int element, const GroupEvent& e) {
    groups[groupKey(group, element)].push_back(e);
}

void SongEvents::sort() {
    std::stable_sort(boosts.begin(), boosts.end(), [](const BoostEvent& a, const BoostEvent& b) { return a.time < b.time; });
    for (auto& l : basic) std::stable_sort(l.second.begin(), l.second.end(), [](const BasicEvent& a, const BasicEvent& b) { return a.time < b.time; });
    for (auto& l : groups) std::stable_sort(l.second.begin(), l.second.end(), [](const GroupEvent& a, const GroupEvent& b) { return a.time < b.time; });
}

/// Index of the last element at or before time, or -1.
template <typename T>
static int lastAt(const std::vector<T>& list, float time) {
    int lo = 0, hi = (int)list.size() - 1, result = -1;
    while (lo <= hi) {
        int mid = (lo + hi) / 2;
        if (list[mid].time <= time) { result = mid; lo = mid + 1; }
        else hi = mid - 1;
    }
    return result;
}

bool SongEvents::boostAt(float time) const {
    int i = lastAt(boosts, time);
    return i >= 0 && boosts[i].on;
}

// The game's light values: 1-4 colour 1 (blue), 5-8 colour 0 (red), 9-12 white;
// in each group of four: on, flash, fade, transition. 0 is off.
static int colorTypeOf(int value) { return value >= 9 && value <= 12 ? 2 : value >= 5 && value <= 8 ? 0 : 1; }
static int actionOf(int value) { return value >= 1 && value <= 12 ? (value - 1) % 4 : -1; }

constexpr float kFlashSeconds = 0.6f, kFadeSeconds = 1.5f, kHighlight = 1.5f;

bool SongEvents::trySampleBasic(int type, float time, const Palette& palette, LightSample& sample) const {
    sample = LightSample();
    auto it = basic.find(type);
    if (it == basic.end()) return false;
    auto& list = it->second;
    int i = lastAt(list, time);
    if (i < 0) return false;

    bool boost = boostAt(time);
    auto& e = list[i];
    int action = actionOf(e.value);
    Rgba color = palette.environment(colorTypeOf(e.value), boost);
    float intensity = action < 0 ? 0.f : std::max(0.f, e.floatValue);
    float since = time - e.time;

    if (action == 1) {
        float p = std::min(1.f, since / kFlashSeconds);
        intensity *= 1.f + (kHighlight - 1.f) * (1.f - Ease::outCubic()(p));
    } else if (action == 2) {
        float p = std::min(1.f, since / kFadeSeconds);
        intensity *= kHighlight * (1.f - Ease::outCubic()(p));
    }

    // A following "transition" event blends from this state into itself.
    if (action != 1 && action != 2 && i + 1 < (int)list.size() && actionOf(list[i + 1].value) == 3) {
        auto& next = list[i + 1];
        float span = next.time - e.time;
        if (span > 0) {
            float p = std::max(0.f, std::min(1.f, since / span));
            Rgba nextColor = palette.environment(colorTypeOf(next.value), boost);
            // Fading up from "off" keeps the destination colour instead of passing through another.
            color = action < 0 ? nextColor : Rgba::lerp(color, nextColor, p);
            intensity += (std::max(0.f, next.floatValue) - intensity) * p;
        }
    }
    sample.color = color;
    sample.intensity = intensity;
    return true;
}

bool SongEvents::trySampleGroup(int group, int element, float time, const Palette& palette, LightSample& sample) const {
    sample = LightSample();
    auto it = groups.find(groupKey(group, element));
    if (it == groups.end()) return false;
    auto& list = it->second;
    int i = lastAt(list, time);
    if (i < 0) return false;

    bool boost = boostAt(time);
    auto& e = list[i];
    Rgba color = palette.environment(e.colorType, boost);
    float intensity = std::max(0.f, e.brightness);
    if (e.strobePerBeat > 0 && std::fmod((clock.beatAtTime(time) - clock.beatAtTime(e.time)) * e.strobePerBeat, 1.f) >= 0.5f) intensity = 0;
    if (i + 1 < (int)list.size() && list[i + 1].transition) {
        auto& next = list[i + 1];
        float span = next.time - e.time;
        if (span > 0) {
            float p = std::max(0.f, std::min(1.f, (time - e.time) / span));
            color = Rgba::lerp(color, palette.environment(next.colorType, boost), p);
            intensity += (std::max(0.f, next.brightness) - intensity) * p;
        }
    }
    sample.color = color;
    sample.intensity = intensity;
    return true;
}

SongEvents SongEvents::demo(float seconds) {
    SongEvents song;
    song.length = seconds;
    const float beat = 0.5f;
    int count = (int)(seconds / beat);
    for (int b = 0; b < count; b++) {
        float t = b * beat;
        int phrase = b / 16 % 2;
        int a = phrase == 0 ? 1 : 5;
        int other = phrase == 0 ? 5 : 1;
        if (b % 4 == 0) { song.addBasic(0, t, a + 1, 1); song.addBasic(4, t, other + 2, 1); }
        if (b % 8 == 0) { song.addBasic(1, t, other, 1); song.addBasic(8, t, 0, 1); }
        if (b % 8 == 4) { song.addBasic(1, t, a + 3, 1); song.addBasic(9, t, 0, 1); }
        if (b % 2 == 0) song.addBasic(2, t, a + 2, 1); else song.addBasic(3, t, other + 2, 1);
        if (b % 16 == 0) { song.addBasic(12, t, 1 + b / 16 % 4, 1); song.addBasic(13, t, 1 + (b / 16 + 2) % 4, 1); }
        if (b % 32 == 16) song.boosts.push_back({t, true});
        if (b % 32 == 0) song.boosts.push_back({t, false});
    }
    song.sort();
    return song;
}

}  // namespace ce
