import * as React from "react"

const MOBILE_BREAKPOINT = 768
const MOBILE_QUERY = `(max-width: ${MOBILE_BREAKPOINT - 1}px)`

// B15: the width is read from a media-query subscription instead of setting state inside an effect
// (react-hooks/set-state-in-effect). Below 768 px is mobile, it updates on resize, and the server render is not mobile.
function subscribe(onChange: () => void) {
  const mql = window.matchMedia(MOBILE_QUERY)
  mql.addEventListener("change", onChange)
  return () => mql.removeEventListener("change", onChange)
}

export function getIsMobileSnapshot() {
  return window.innerWidth < MOBILE_BREAKPOINT
}

export function getIsMobileServerSnapshot() {
  return false
}

export function useIsMobile() {
  return React.useSyncExternalStore(subscribe, getIsMobileSnapshot, getIsMobileServerSnapshot)
}
