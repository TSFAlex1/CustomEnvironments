// What happens in a song, in seconds: beats, lights, boost (twin of SongEvents.cs). Filled from the game's
// beatmap data (or made up for previews). Everything here is a pure function of time.
#pragma once
#include <map>
#include <vector>

#include "core/values.hpp"

namespace ce {

/// Converts beats to song seconds, following BPM changes.
class BeatClock {
public:
    explicit BeatClock(float bpm = 120) { bpms_.push_back(bpm > 0 ? bpm : 120); }
    /// Call in increasing time order.
    void addChange(float time, float bpm);
    float timeOfBeat(float beat) const;
    float beatAtTime(float time) const;
private:
    std::vector<float> times_{0}, beats_{0}, bpms_;
};

struct BasicEvent { float time = 0; int value = 0; float floatValue = 0; };
struct BoostEvent { float time = 0; bool on = false; };
struct GroupEvent {
    float time = 0;
    int colorType = 0;           // 0 colour0, 1 colour1, 2 white
    float brightness = 0;
    bool transition = false;     // the previous state blends into this one
    float strobePerBeat = 0;
};
struct LightSample { Rgba color; float intensity = 0; };

class SongEvents {
public:
    BeatClock clock{120};
    float length = 600;
    std::vector<BoostEvent> boosts;
    std::map<int, std::vector<BasicEvent>> basic;
    std::map<long long, std::vector<GroupEvent>> groups;

    void addBasic(int type, float time, int value, float floatValue);
    void addGroup(int group, int element, const GroupEvent& e);
    void sort();
    bool boostAt(float time) const;
    bool trySampleBasic(int type, float time, const Palette& palette, LightSample& out) const;
    bool trySampleGroup(int group, int element, float time, const Palette& palette, LightSample& out) const;
    static long long groupKey(int group, int element) { return ((long long)group << 32) | (unsigned)element; }

    /// A looping light show used to preview environments without a map.
    static SongEvents demo(float seconds = 600);
};

}  // namespace ce
