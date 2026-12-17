// The settings page ("Mod Settings" > "Custom Environments"). The same switches as the PC mod's menu;
// everything is saved to config.json straight away.
#include <string>
#include <vector>

#include "game/runtime.hpp"
#include "game/ui.hpp"
#include "game/unity.hpp"

#include "bsml/shared/BSML-Lite.hpp"
#include "bsml/shared/BSML.hpp"

#include "HMUI/ViewController.hpp"
#include "TMPro/FontStyles.hpp"

namespace ce::game::ui {

namespace {

void didActivate(HMUI::ViewController* self, bool firstActivation, bool, bool) {
    if (!firstActivation) return;
    guarded("Building the settings page", [&] {
        auto& library = runtime::library();
        library.refresh();   // picks up environments copied in since the game started
        auto* container = BSML::Lite::CreateScrollableSettingsContainer(self->get_transform());
        auto* parent = container->get_transform().ptr();

        BSML::Lite::CreateText(parent, "Maps can bring their own environment. These switches control what happens then.",
                               TMPro::FontStyles::Normal, 3.2f);

        BSML::Lite::CreateToggle(parent, "Custom environments", library.settings.enabled, [](bool value) {
            auto& lib = runtime::library();
            lib.settings.enabled = value;
            lib.save();
        });
        BSML::Lite::CreateToggle(parent, "Use the environment a map asks for", library.settings.allowMapEnvironments, [](bool value) {
            auto& lib = runtime::library();
            lib.settings.allowMapEnvironments = value;
            lib.save();
        });
        BSML::Lite::CreateToggle(parent, "Show a notice when something goes wrong", library.settings.showMessages, [](bool value) {
            auto& lib = runtime::library();
            lib.settings.showMessages = value;
            lib.save();
        });

        // The map that was played last: turn its environment off (or on again) without touching anything else.
        if (auto* current = runtime::current(); current && !current->levelId.empty()) {
            const bool off = library.isMapDisabled(current->levelId);
            BSML::Lite::CreateText(parent, "Last played map: " + std::string(current->environment ? current->environment->definition->name : "no custom environment"),
                                   TMPro::FontStyles::Normal, 3.f);
            BSML::Lite::CreateToggle(parent, "Skip the custom environment on this map", off, [id = current->levelId](bool value) {
                auto& lib = runtime::library();
                lib.setMapDisabled(id, value);
                lib.save();
            });
        }

        BSML::Lite::CreateText(parent, "Installed environments", TMPro::FontStyles::Bold, 3.6f);
        if (library.installed.empty())
            BSML::Lite::CreateText(parent, "None yet. Copy folders or .bsenv files into the Environments folder.", TMPro::FontStyles::Normal, 3.f);
        for (auto& env : library.installed) {
            const std::string label = env.error.empty() ? env.name : env.name + " (broken)";
            BSML::Lite::CreateToggle(parent, label, env.error.empty() && library.isEnabled(env.id), [id = env.id](bool value) {
                auto& lib = runtime::library();
                lib.setEnabled(id, value);
                lib.save();
            });
        }
    });
}

}  // namespace

void registerSettings() {
    BSML::Register::RegisterSettingsMenu("Custom Environments", didActivate, false);
}

}  // namespace ce::game::ui
