/* What the DAC only does up to a certain sample rate: Local PEQ and the optical output. Everything else goes on above it. */

import { confirm } from './dom.js';
import { MOST_RATE, S, kiloHertz } from './state.js';

const upTo = (what) => `The DAC supports ${what} at sample rates up to ${kiloHertz(MOST_RATE)}.`;

/** Asks before something stops working at this rate. The answer is true if nothing does. */
export function mayUse(rate, { peq, optical }) {
  if (!(rate > MOST_RATE) || !(peq || optical)) return true;
  const what = peq && optical ? 'Local PEQ and optical output' : peq ? 'Local PEQ' : 'Optical output';
  const which = peq && optical ? 'them' : peq ? 'Local PEQ' : 'optical output';
  return confirm(`${what} ${peq && optical ? 'are' : 'is'} not supported at ${kiloHertz(rate)}`, upTo(which), 'Continue');
}

/** The rate the DAC gets now. */
export const rateNow = () => S.v.rate;

/** What to add when Local PEQ is chosen at a rate it does not work at. */
export const peqLimit = () => (rateNow() > MOST_RATE ? ' ' + upTo('Local PEQ') : '');
