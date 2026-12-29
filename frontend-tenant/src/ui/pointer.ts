/** Touch screens: focusing a field opens the keyboard, and Enter is the only way to a new line. */
export const isTouch = () => window.matchMedia('(pointer: coarse)').matches;
