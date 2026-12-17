// Turns JSON into the model, collecting readable problems instead of throwing (twin of Parser.cs).
#pragma once
#include <memory>
#include <string>
#include <string_view>
#include <vector>

#include "core/json.hpp"
#include "core/model.hpp"
#include "core/scene.hpp"

namespace ce::parser {

/// Reads a JSON object; reports an error and returns false when it is not valid JSON or not an object.
bool readObject(std::string_view text, const std::string& file, Problems& problems, json::Value& out);

/// Null (nullptr) when the definition cannot be used; problems says why.
std::unique_ptr<EnvironmentDefinition> parseEnvironment(std::string_view text, Problems& problems);

/// A map's events file: {"formatVersion":1,"events":[...]}.
std::vector<MovementEvent> parseEventsFile(std::string_view text, const std::string& file, Problems& problems);

/// Warns about event targets that match nothing.
void checkTargets(const EnvironmentDefinition& def, const std::vector<MovementEvent>& events, const std::string& where, Problems& problems);

/// Channel name -> basic event type ("backLights" = 0, ...). Returns -1 for unknown names.
int channelType(const std::string& name);

}  // namespace ce::parser
