#pragma once

#include "scotland2/shared/modloader.h"

// beatsaber-hook 6 (game 1.40.x) keeps its headers in shared/utils; version 9 (game 1.45.x) rewrote them in shared.
#if __has_include("beatsaber-hook/shared/hooking.hpp")
#define CE_HOOK9 1
#include "beatsaber-hook/shared/hooking.hpp"
#include "beatsaber-hook/shared/safeptr.hpp"
#else
#define CE_HOOK9 0
#include "beatsaber-hook/shared/utils/hooking.hpp"
#include "beatsaber-hook/shared/utils/il2cpp-functions.hpp"
#include "beatsaber-hook/shared/utils/logging.hpp"
#endif

#include "paper2_scotland2/shared/logger.hpp"

#include "_config.hpp"

constexpr auto PaperLogger = Paper::ConstLoggerContext("CustomEnvironments");
