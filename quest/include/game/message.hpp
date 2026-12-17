// A short notice in front of the player, used to explain why an environment did not load.
#pragma once
#include <string>

#include "game/unity.hpp"

namespace ce::game {

class FloatingMessage {
public:
    FloatingMessage(const std::string& text, bool problem, float seconds);
    ~FloatingMessage() { dispose(); }
    FloatingMessage(const FloatingMessage&) = delete;
    FloatingMessage& operator=(const FloatingMessage&) = delete;

    void tick();
    void dispose();

private:
    Keep<UnityEngine::GameObject> root_;
    float remaining_;
};

}  // namespace ce::game
