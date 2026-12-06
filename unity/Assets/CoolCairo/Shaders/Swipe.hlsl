// Before/after swipe (SwipeView): pixels left of the divider show the "left" state (today, or a
// saved plan), pixels right of it the current plan.
//   _CoolCairoSwipe: the divider as a fraction of the screen width; 0 = off (all current plan),
//   above 1 = the whole view shows the left state (flip mode, and the left camera of 2-up).
//   _Side on a material: 0 everywhere, 1 only right of the divider (the current plan's trees and
//   rings), -1 only left of it (the left plan's trees and rings).
#ifndef COOLCAIRO_SWIPE_INCLUDED
#define COOLCAIRO_SWIPE_INCLUDED

float _CoolCairoSwipe;

// 1 where this pixel shows the left state.
float SwipeLeft(float4 positionCS)
{
    return (positionCS.x / _ScaledScreenParams.x) < _CoolCairoSwipe ? 1.0 : 0.0;
}

// Drop the pixel when it is on the side this object does not belong to.
void SwipeClip(float4 positionCS, float side)
{
    float left = SwipeLeft(positionCS);
    if (side > 0.5 && left > 0.5) discard;
    if (side < -0.5 && left < 0.5) discard;
}

#endif
