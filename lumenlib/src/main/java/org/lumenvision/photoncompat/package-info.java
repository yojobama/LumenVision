/**
 * PhotonLib's class names on top of LumenVision's nodes, for porting existing robot code.
 *
 * <p><b>Prefer the native API ({@code org.lumenvision.lib}) for new code.</b> This layer maps PhotonVision's pipeline
 * model onto LumenVision's detector nodes, so some calls behave differently from PhotonVision (pipeline indexes, driver
 * mode, {@code MULTI_TAG_PNP_ON_RIO}), and it cannot expose what only LumenVision has, such as tracked object IDs,
 * constrained solves, depth and recording control. Use it to get an existing robot running, then move to the native
 * classes.
 */
package org.lumenvision.photoncompat;
