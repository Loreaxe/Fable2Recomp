// refii - what the guest asks the console's guide for, kept for the shell
//
// The shell draws the guide: the system message boxes, the achievements page, the gamer card and the
// player pages. The SDK hands each request over (rex/xam/guide.h); it is kept here until the shell
// asks for it (RefiiSystemMessageBoxFront, RefiiGamerCardRequest, RefiiPlayerPageRequest) and answers.
// Who signs in at a second pad is decided here too.
#pragma once

#include <rex/xam/guide.h>

namespace refii {

/// The one guide host. Set at each title launch, before the guest runs; what an earlier title left
/// waiting is forgotten then.
rex::xam::IGuideHost& GuideHostForLaunch();

}  // namespace refii
