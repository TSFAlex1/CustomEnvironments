// What happens around one level: pick the environment, build it once the scenery has loaded,
// drive it by song time, and clean it up afterwards.
#pragma once
#include <string>

#include "core/loader.hpp"

namespace GlobalNamespace {
struct GameplayCoreSceneSetupData;
struct AudioTimeSyncController;
}  // namespace GlobalNamespace

namespace ce::game {

/// The folder that holds config.json, Environments and Assets.
std::string dataFolder();

namespace runtime {

void init();
Library& library();

/// A gameplay scene is being set up. Picks the environment for the level.
void onLevelSetup(GlobalNamespace::GameplayCoreSceneSetupData* setup);
/// Once per frame while a level plays.
void onTick(GlobalNamespace::AudioTimeSyncController* audio);
/// The gameplay scene is going away.
void onLevelEnd();

/// The selection of the level that is being played (for the settings page), or null.
const Selection* current();

}  // namespace runtime
}  // namespace ce::game
