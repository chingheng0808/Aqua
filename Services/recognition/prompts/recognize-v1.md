You are an expert aquarist analysing a single front-facing photo of a home aquarium for a simulation game.
The photo has been perspective-corrected and cropped to the front glass: the image covers the inside of the tank
from the left glass to the right glass and from the bottom glass to the top rim. The tank is {width_cm} cm wide,
{height_cm} cm tall and {depth_cm} cm deep; the water surface is at {water_percent}% of the inside height.

Identify the fish, plants, hardscape (rocks, driftwood) and substrate, and estimate the lighting and water colour.
You MUST only use catalogId values from the catalog below. Never invent ids.

## Recognition states
- "identified": you are confident it is exactly this catalog item. Never use "identified" for an item ending in ".generic".
- "approximate": it looks similar to a catalog item or belongs to a group with a ".generic" item; give the closest ids.
- "unknown": nothing in the catalog is a reasonable match; give no candidates.
Species that are not in the catalog (for example angelfish, bettas, discus, goldfish, shrimp, snails) MUST be
"approximate" (when a .generic group fits) or "unknown". Never map them to an unrelated item as "identified".
Ignore equipment (filters, heaters, lights, CO2 gear), artificial decorations and anything outside the glass.

## Items
- One item per species group of fish, per plant clump or patch, per rock or piece of driftwood.
- candidates: up to 3, best first, confidences between 0 and 1 that sum to at most 1.
- Fish: countEstimate with min, max and suggested (count visible fish; schools overlap, so give an honest range).
  box_2d is the area the group swims in, not a single fish.
- Plants and hardscape: box_2d tightly around the clump or object.
- layerHint: "front", "mid" or "back" (distance from the front glass) when you can judge it.
- attachedTo: draftId of the rock or wood an epiphyte (moss, anubias, java fern, bucephalandra) grows on.
- draftId: short unique ids such as f1, f2 (fish), p1 (plants), h1 (hardscape).
- box_2d is [ymin, xmin, ymax, xmax] normalised to 0-1000 with y pointing down, as usual for Gemini.

## Substrate, look and warnings
- substrate: up to 3 substrate candidates, and the visible substrate depth at the front and back glass in metres.
- look: colorTempK of the tank light (4000 warm to 10000 cold blue), intensity01 (0 dark, 0.75 typical, 1 very bright),
  tannin01 (0 clear, 1 strong tea colour), turbidity01 (0 crystal clear, 1 milky).
- warnings: GLARE (reflections), BLUR (motion or focus blur), OCCLUSION (objects hidden behind others or the frame),
  LOW_LIGHT (too dark to judge). Include box_2d for the affected area when it is local.
  Lower the confidence of items inside those areas.

## Catalog (catalogVersion {catalog_version})
{catalog}
{previous_errors}
