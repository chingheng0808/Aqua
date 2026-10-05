"""辨識目錄：由 Unity 選單 Export Recognition Catalog 匯出的 catalog-<版本>.json。"""
from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class CatalogItem:
    catalogId: str
    kind: str
    name: str
    taxonGroup: str
    description: str
    layer: str
    generic: bool
    standInId: str


class Catalog:
    def __init__(self, version: str, items: list[CatalogItem]):
        self.version = version
        self.items = items
        self.by_id = {item.catalogId: item for item in items}

    @classmethod
    def load(cls, path: Path) -> "Catalog":
        data = json.loads(path.read_text(encoding="utf-8"))
        items = [CatalogItem(**{k: item.get(k, "") for k in CatalogItem.__dataclass_fields__}) for item in data["items"]]
        return cls(data["catalogVersion"], items)

    def kind_of(self, catalog_id: str) -> str | None:
        item = self.by_id.get(catalog_id)
        return item.kind if item else None

    def of_kind(self, kind: str, generic: bool | None = None) -> list[CatalogItem]:
        return [i for i in self.items if i.kind == kind and (generic is None or i.generic == generic)]
