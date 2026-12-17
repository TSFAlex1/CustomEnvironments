#include "game/runtime.hpp"

#include <memory>

#include "game/hider.hpp"
#include "game/message.hpp"
#include "game/mirrors.hpp"
#include "game/scene.hpp"
#include "game/unity.hpp"

#include "GlobalNamespace/AudioTimeSyncController.hpp"
#include "GlobalNamespace/BPMChangeBeatmapEventData.hpp"
#include "GlobalNamespace/BasicBeatmapEventData.hpp"
#include "GlobalNamespace/BeatmapDataItem.hpp"
#include "GlobalNamespace/BeatmapKey.hpp"
#include "GlobalNamespace/BeatmapLevel.hpp"
#include "GlobalNamespace/ColorBoostBeatmapEventData.hpp"
#include "GlobalNamespace/ColorScheme.hpp"
#include "GlobalNamespace/GameplayCoreSceneSetupData.hpp"
#include "GlobalNamespace/IReadonlyBeatmapData.hpp"
#include "GlobalNamespace/LightColorBeatmapEventData.hpp"
#include "System/Collections/Generic/LinkedList_1.hpp"
#include "System/Collections/Generic/LinkedListNode_1.hpp"
#include "songcore/shared/SongLoader/CustomBeatmapLevel.hpp"

#if defined(CE_GAME_V1_40_8)
#include "GlobalNamespace/BeatmapCharacteristicSO.hpp"
#endif

namespace ce::game {

std::string dataFolder() { return "/sdcard/ModData/com.beatgames.beatsaber/Mods/CustomEnvironments"; }

namespace runtime {
namespace {

std::unique_ptr<Library> gLibrary;

struct Level {
    Selection selection;
    bool hasSelection = false;
    Hold<GlobalNamespace::GameplayCoreSceneSetupData> setup;
    std::unique_ptr<SceneBuilder> builder;
    std::unique_ptr<VanillaHider> hider;
    std::unique_ptr<MirrorControl> mirrors;
    std::unique_ptr<FloatingMessage> message;
    bool initialized = false;
    bool pending = false;
    int frames = 0, waited = 0;
};
std::unique_ptr<Level> gLevel;

void logWarn(const std::string& s) { PaperLogger.warn("{}", s); }
void logInfo(const std::string& s) { PaperLogger.info("{}", s); }

const char* const kDifficulties[] = {"Easy", "Normal", "Hard", "Expert", "ExpertPlus"};

std::string characteristicOf(const GlobalNamespace::BeatmapKey& key) {
#if defined(CE_GAME_V1_40_8)
    auto characteristic = key.beatmapCharacteristic;
    return characteristic ? std::string(characteristic->get_serializedName()) : std::string("Standard");
#else
    // From 1.45 the key holds a fixed list of characteristics; maps with a custom one are treated like Standard here,
    // so a request has to be written for the difficulty alone ("ExpertPlus") rather than "Lawless/ExpertPlus".
    static const char* const names[] = {"Standard", "OneSaber", "Legacy", "NoArrows", "360Degree", "90Degree"};
    const int value = static_cast<int>(key.characteristic);
    return value >= 0 && value < 6 ? names[value] : "Standard";
#endif
}

std::string mapFolderOf(GlobalNamespace::BeatmapLevel* level) {
    if (!level) return {};
    if (auto* custom = tryCast<SongCore::SongLoader::CustomBeatmapLevel>(level))
        return std::string(custom->get_customLevelPath());
    return {};
}

Rgba color(const UnityEngine::Color& c) { return Rgba(c.r, c.g, c.b, 1.f); }

Palette paletteOf(GlobalNamespace::ColorScheme* scheme) {
    Palette p;
    if (!scheme) return p;
    p.color0 = color(scheme->get_environmentColor0());
    p.color1 = color(scheme->get_environmentColor1());
    p.white = color(scheme->get_environmentColorW());
    const bool boost = scheme->get_supportsEnvironmentColorBoost();
    p.color0Boost = boost ? color(scheme->get_environmentColor0Boost()) : p.color0;
    p.color1Boost = boost ? color(scheme->get_environmentColor1Boost()) : p.color1;
    p.whiteBoost = boost ? color(scheme->get_environmentColorWBoost()) : p.white;
    p.saberA = color(scheme->get_saberAColor());
    p.saberB = color(scheme->get_saberBColor());
    return p;
}

/// data is what the game is playing, so effect filters are already applied.
SongEvents songOf(GlobalNamespace::IReadonlyBeatmapData* data, float bpm, float length) {
    SongEvents song;
    song.length = length;
    song.clock = BeatClock(bpm);
    if (!data) return song;
    auto items = data->get_allBeatmapDataItems();
    if (!items) return song;
    for (auto* node = items->get_First(); node; node = node->get_Next()) {
        auto* item = node->get_Value();
        if (!item) continue;
        if (auto* e = tryCast<GlobalNamespace::BasicBeatmapEventData>(item)) {
            song.addBasic(static_cast<int>(e->basicBeatmapEventType), e->get_time(), e->value, e->floatValue);
        } else if (auto* b = tryCast<GlobalNamespace::ColorBoostBeatmapEventData>(item)) {
            song.boosts.push_back({b->get_time(), b->boostColorsAreOn});
        } else if (auto* c = tryCast<GlobalNamespace::BPMChangeBeatmapEventData>(item)) {
            song.clock.addChange(c->get_time(), c->bpm);
        } else if (auto* l = tryCast<GlobalNamespace::LightColorBeatmapEventData>(item)) {
            GroupEvent g;
            g.time = l->get_time();
            g.colorType = static_cast<int>(l->colorType);
            g.brightness = l->brightness;
            g.transition = !l->usePreviousValue && static_cast<int>(l->easeType) != 0;
            g.strobePerBeat = (float)l->strobeBeatFrequency;
            song.addGroup(l->groupId, l->elementId, g);
        }
    }
    song.sort();
    return song;
}

bool isEnvironmentScene(const std::string& name) {
    return name.size() >= 11 && name.compare(name.size() - 11, 11, "Environment") == 0 && name != "MenuEnvironment";
}

bool ready(const LoadedEnvironment& env) {
    bool anyLit = false, anyMirror = false;
    for (auto& [name, m] : env.definition->materials) {
        anyLit = anyLit || m.isLit();
        anyMirror = anyMirror || m.kind == MaterialKind::Mirror;
    }
    return (!anyLit || litTemplate::available()) && (!anyMirror || !mirrors::vanilla().empty());
}

void hideVanilla(Level& level) {
    if (level.hider) { level.hider->hide(); level.hider->hideRings(); }
    if (level.mirrors) level.mirrors->apply();
}

void tearDown(Level& level) {
    if (level.hider) level.hider->restore();
    level.hider.reset();
    if (level.mirrors) level.mirrors->restore();
    level.mirrors.reset();
    level.builder.reset();
}

void build(Level& level, GlobalNamespace::AudioTimeSyncController* audio) {
    auto* setup = level.setup.ptr();
    auto* beatmapLevel = setup->beatmapLevel;
    level.builder = std::make_unique<SceneBuilder>(level.selection.environment);
    auto song = songOf(setup->transformedBeatmapData, beatmapLevel ? beatmapLevel->beatsPerMinute : 120.f,
                       beatmapLevel ? beatmapLevel->songDuration : 600.f);
    level.builder->start(song, paletteOf(setup->colorScheme), level.selection.mapEvents, audio->get_songTime());
    level.mirrors = std::make_unique<MirrorControl>(level.builder->mirrorPlane());
    hideVanilla(level);
    PaperLogger.info("Loaded environment {} ({}), {} objects", level.selection.environment->definition->id, level.selection.origin,
                     level.builder->objectCount());
}

void fail(Level& level, const char* what, const std::string& error) {
    PaperLogger.error("{}: {}", what, error);
    tearDown(level);
    level.message = std::make_unique<FloatingMessage>("Custom environment failed to load. See the log.", true, 7.f);
}

void initialize(Level& level, GlobalNamespace::AudioTimeSyncController* audio) {
    level.initialized = true;
    if (!level.hasSelection) return;
    auto& selection = level.selection;
    if (!selection.message.empty() && gLibrary->settings.showMessages)
        level.message = std::make_unique<FloatingMessage>(selection.message, selection.isProblem, 7.f);
    if (!selection.environment) return;

    level.hider = std::make_unique<VanillaHider>(isEnvironmentScene);
    // Lit and mirror materials are copied from the game's scenery, which may still be loading.
    if (!ready(*selection.environment)) { level.pending = true; hideVanilla(level); return; }
    try { build(level, audio); }
    catch (const std::exception& e) { fail(level, "The custom environment failed to load", e.what()); }
}

}  // namespace

void init() {
    setLogger(logWarn, logInfo);
    gLibrary = std::make_unique<Library>(dataFolder());
    gLibrary->refresh();
    if (!gLibrary->configWarning.empty()) PaperLogger.warn("{}", gLibrary->configWarning);
    PaperLogger.info("Data folder {}: {} environments installed", dataFolder(), gLibrary->installed.size());
}

Library& library() {
    if (!gLibrary) init();
    return *gLibrary;
}

const Selection* current() { return gLevel && gLevel->hasSelection ? &gLevel->selection : nullptr; }

void onLevelSetup(GlobalNamespace::GameplayCoreSceneSetupData* setup) {
    onLevelEnd();
    if (!setup) return;
    guarded("Choosing the environment", [&] {
        auto level = std::make_unique<Level>();
        level->setup = setup;
        auto key = setup->beatmapKey;
        const int difficulty = static_cast<int>(key.difficulty);
        const std::string levelId = key.levelId ? std::string(key.levelId) : std::string();
        level->selection = session::resolve(library(), mapFolderOf(setup->beatmapLevel), characteristicOf(key),
                                            difficulty >= 0 && difficulty <= 4 ? kDifficulties[difficulty] : "ExpertPlus", levelId);
        level->selection.levelId = levelId;
        level->hasSelection = true;
        gLevel = std::move(level);
    });
}

void onTick(GlobalNamespace::AudioTimeSyncController* audio) {
    if (!gLevel || !audio) return;
    Level& level = *gLevel;
    try {
        if (!level.initialized) initialize(level, audio);
        if (level.message) level.message->tick();

        if (level.pending) {
            // Waits up to about three seconds, then builds anyway (lit materials fall back to flat colours).
            level.waited++;
            if (level.waited % 5 == 0) hideVanilla(level);
            if (level.waited < 180 && !ready(*level.selection.environment)) return;
            level.pending = false;
            try { build(level, audio); }
            catch (const std::exception& e) { fail(level, "The custom environment failed to load", e.what()); }
            return;
        }
        if (!level.builder) return;

        // Rings and some effects appear a few frames late.
        level.frames++;
        if (level.frames == 2 || level.frames == 10 || level.frames == 60) hideVanilla(level);
        else if (level.frames % 120 == 0 && level.hider) level.hider->reassert();
        level.builder->update(audio->get_songTime());
    } catch (const std::exception& e) {
        PaperLogger.error("The custom environment stopped: {}", e.what());
        tearDown(level);
    } catch (...) {
        PaperLogger.error("The custom environment stopped with an unknown error");
        tearDown(level);
    }
}

void onLevelEnd() {
    if (!gLevel) return;
    guarded("Cleaning up the environment", [&] {
        tearDown(*gLevel);
        if (gLevel->message) gLevel->message->dispose();
    });
    gLevel.reset();
}

}  // namespace runtime
}  // namespace ce::game
