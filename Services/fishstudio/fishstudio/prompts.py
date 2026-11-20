"""送給 Gemini 的提示（版本寫入 manifest）。沿用 fish-kit gen_refs.sh、ask_pect.txt、ask_eye.txt 的要求，座標改用 Gemini 慣用的 0–1000 正規化。"""
from __future__ import annotations

from .species import BACKGROUND_HEX, SpeciesMeta

PROMPT_VERSION = "fishstudio-v2"

COMMON = ("Photorealistic museum-grade scientific photograph, 16:9 landscape. The whole fish is shown, nothing cropped, centered, "
          "filling about 85% of the image width, with every fin fully spread and clearly separated from the body, with margin around every fin. "
          "Uniform plain {bg_name} studio background ({bg}) with no gradient, no shadow, no reflection, no props, no plants, no other fish, no text, "
          "no watermark. The mouth is fully CLOSED and the gill cover lies flat and closed. Soft even studio lighting, razor-sharp detail of "
          "scales and fin rays, natural colours of a live fish. Unretouched real photograph, not an illustration.")


def reference_prompt(meta: SpeciesMeta, reference_count: int) -> str:
    bg = BACKGROUND_HEX[meta.background]
    bg_name = "dark charcoal-gray" if meta.background == "dark" else "medium neutral gray, clearly lighter than the fish"
    refs = (f" The {reference_count} attached photo(s) show this species: use them only to get the anatomy, proportions, colours and "
            "markings right. Reconstruct the fish independently; do not copy their composition, background, plants or other fish."
            if reference_count else "")
    return (f"Generate ONE image of a single adult {meta.scientificName}, about {meta.lengthCm:g} cm long, in a perfect orthographic lateral "
            f"side view facing LEFT (snout on the left, back up), body held perfectly straight and horizontal. {meta.appearancePrompt}{refs} "
            + COMMON.format(bg=bg, bg_name=bg_name))


def nofins_prompt(meta: SpeciesMeta) -> str:
    return ("Edit the attached image. Remove ALL of the fish's fins: every dorsal fin (and adipose fin), the tail (caudal) fin, the anal fin, "
            "the pectoral fins and the pelvic fins, including any long thread-like pelvic rays. Where a fin stuck out beyond the body, replace it "
            "with the same plain background colour as the rest of the image (keep the background EXACTLY the same colour and brightness). Where "
            "the pectoral fin lay over the flank, fill that area with the fish's own skin and scales, continuing the surrounding pattern, colours "
            "and lighting naturally. The body should end at a clean narrow caudal peduncle. Keep everything else identical: exactly the same "
            "framing, image size and aspect ratio, fish position and size, head, mouth, eye, body outline, colours, markings and lighting. "
            "No reframing, no recentering, no zoom.")


def pect_prompt(meta: SpeciesMeta) -> str:
    return (f"This image is a crop of a photograph of a {meta.scientificName} seen exactly from its LEFT side (snout points LEFT). Its pectoral "
            "fin will be cut out as a separate flapping sheet, so I need its exact outline. Find the pectoral fin on the near side: the paired "
            "fin just behind the gill cover, on the lower half of the flank. Do not confuse it with the pelvic fins under the belly, the dorsal "
            "fin, or the gill cover edge. Give coordinates as [y, x] normalized to 0-1000 over THIS image (y down). "
            "pectoral: the whole fin outline as ONE closed polygon of 16-40 points in order, following the membrane and ray tips closely "
            "(include semi-transparent membrane; exclude the scaled body skin). base: the fin base where it attaches to the body, as 2 points "
            "[upper end, lower end]. found: false if no pectoral fin is visible.")


def eye_prompt(meta: SpeciesMeta) -> str:
    return (f"This image is the head of a {meta.scientificName} photographed exactly from its LEFT side (snout points LEFT). The eye will be "
            "replaced by a round 3D eyeball textured with this photo. Return box_2d = [ymin, xmin, ymax, xmax] normalized to 0-1000 over THIS "
            "image for the WHOLE visible eyeball: the outer edge of the coloured iris ring, not just the black pupil. found: false if no eye is visible.")


def qa_prompt(meta: SpeciesMeta) -> str:
    return (f"Image 1 is a render of a 3D model of {meta.scientificName}. Image 2 is the reference photograph it was built from. The intended "
            f"appearance is: {meta.appearancePrompt} Judge only what is visible. Does the model match the species appearance and the reference "
            "(body shape, colours, markings, fins)? List concrete problems (missing or extra fins, wrong colours or markings, holes, background "
            "colour baked into the body, broken silhouette). Note that Image 1 is lit by a neutral preview light, so slightly paler colours alone "
            "are not a problem. Write each problem as one short sentence in Traditional Chinese (zh-TW), at most 5. score: 0-1 overall match.")
