#include "main.hpp"

#include "bsml/shared/BSML.hpp"
#include "custom-types/shared/register.hpp"

#include "game/runtime.hpp"
#include "game/ui.hpp"

#include "GlobalNamespace/AudioTimeSyncController.hpp"
#include "GlobalNamespace/GameplayCoreInstaller.hpp"

static modloader::ModInfo modInfo{MOD_ID, VERSION, 0};

// The hooks sit on methods whose signatures are the same in every supported game version
// (the level start methods are not), and every one of them is wrapped so a mistake here never crashes the game.

// The gameplay scene is being set up: choose the environment for this level.
MAKE_HOOK_MATCH(GameplayCoreInstaller_InstallBindings, &GlobalNamespace::GameplayCoreInstaller::InstallBindings, void,
                GlobalNamespace::GameplayCoreInstaller* self) {
    GameplayCoreInstaller_InstallBindings(self);
    try {
        ce::game::runtime::onLevelSetup(self->_sceneSetupData);
    } catch (...) {
        PaperLogger.error("Choosing the environment failed");
    }
}

// Runs every frame while a level plays: builds the environment when the scenery is ready, then animates it.
MAKE_HOOK_MATCH(AudioTimeSyncController_Update, &GlobalNamespace::AudioTimeSyncController::Update, void,
                GlobalNamespace::AudioTimeSyncController* self) {
    AudioTimeSyncController_Update(self);
    try {
        ce::game::runtime::onTick(self);
    } catch (...) {
        PaperLogger.error("Updating the environment failed");
    }
}

// The level ends (finished, quit or restarted).
MAKE_HOOK_MATCH(AudioTimeSyncController_OnDestroy, &GlobalNamespace::AudioTimeSyncController::OnDestroy, void,
                GlobalNamespace::AudioTimeSyncController* self) {
    try {
        ce::game::runtime::onLevelEnd();
    } catch (...) {
        PaperLogger.error("Cleaning up the environment failed");
    }
    AudioTimeSyncController_OnDestroy(self);
}

// Called at the early stages of game loading
MOD_EXTERN_FUNC void setup(CModInfo* info) noexcept {
    *info = modInfo.to_c();
    Paper::Logger::RegisterFileContextId(PaperLogger.tag);
    PaperLogger.info("Custom Environments {} for game {}", VERSION, CE_GAME_VERSION);
}

// Called later on in the game loading - a good time to install function hooks
MOD_EXTERN_FUNC void late_load() noexcept {
#if CE_HOOK9
    i2c::functions::initialize();
#else
    il2cpp_functions::Init();
#endif
    custom_types::Register::AutoRegister();
    BSML::Init();

    try {
        ce::game::runtime::init();
    } catch (...) {
        PaperLogger.error("Reading the data folder failed");
    }
    ce::game::ui::registerSettings();

    PaperLogger.info("Installing hooks...");
    INSTALL_HOOK(PaperLogger, GameplayCoreInstaller_InstallBindings);
    INSTALL_HOOK(PaperLogger, AudioTimeSyncController_Update);
    INSTALL_HOOK(PaperLogger, AudioTimeSyncController_OnDestroy);
    PaperLogger.info("Installed all hooks!");
}
