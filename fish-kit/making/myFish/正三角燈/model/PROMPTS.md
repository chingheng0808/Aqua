# 生成記錄

工具：內建 imagegen，非 CLI/API fallback。2026-11-16。

## 標準側面素材

Reference: ../images/Trigonostigma-heteromorpha.jpg

Use case: scientific-educational. Asset: clean texture source for a photoreal 3D game fish. Reference image shows the target species Trigonostigma heteromorpha (harlequin rasbora). Generate ONE individual adult fish, strict orthographic LEFT-facing side profile, back up, perfectly straight horizontal body, mouth closed, operculum closed. Anatomically accurate deep laterally compressed diamond body (not slender espei or hengeli), realistic copper-orange/pink iridescent scales with subtle olive dorsal region, pale silver belly. Very broad near-black blue-black triangular wedge on rear half: tall near-vertical front edge at midbody, pointed taper extending into caudal peduncle. Gold-copper iris and round black pupil. Single red-orange translucent triangular dorsal fin, small translucent pectoral fin spread slightly downward behind gill, pelvic fins, anal fin, forked red-orange caudal fin, all clearly extended and separated. Whole fish centered, fills 85% width with margin around EVERY fin. Landscape 16:9, flat perfectly uniform neutral medium gray background #77777a, no gradient or shadow or floor. Soft even white lighting, sharp natural fine scales and fin rays. No props, no plants, no other fish, no text, no logos, no watermark. Reconstruct independently based on species reference, do not reproduce composition of the reference aquarium photograph.

## 去鰭配對素材

Input: harlequin_rasbora.png

Use case: precise-object-edit. This is a paired source image for 3D silhouette reconstruction. Edit the attached fish image: REMOVE EVERY FIN: dorsal, caudal tail fin, anal fin, both pelvic fins, pectoral fins including the one over the flank. Replace pixels outside the fleshy body with EXACT same neutral gray background at that location. Remove overlying pectoral fin and naturally restore underlying copper fish skin scales. Keep the fleshy body ending at the narrow orange caudal PEDUNCLE at approximately x=1310; remove all tail fin membrane beyond that. Keep exact same 1672 by 941 image size, exact same fish position and scale, exact same body silhouette excluding fins, same eye, mouth, scale pattern, wide triangular black flank marking, belly and lighting. No reframing, no recentering, no change in color or background. The result must show ONLY the finless fish body, no appendages or tail fins whatsoever.
