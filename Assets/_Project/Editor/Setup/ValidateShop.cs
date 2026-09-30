using System;
using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 商店資料驗證（AQ-106）：商品 id 格式與唯一性、分類與引用一致、價格與數量、設備等級不重複、
    /// Data/Shop/ 下的商品都在目錄中，以及造景目錄的造景物與水草都有對應商品。
    /// 另以刻意寫錯的暫存商品確認每一種檢查都抓得到錯誤。不更動任何資產。
    /// </summary>
    public static class ValidateShop
    {
        [MenuItem("Aquarium/Validation/Validate Shop")]
        public static void Run()
        {
            var temporary = new List<Object>();
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                Require(catalog != null && catalog.Products.Count > 0, "請先執行 Build Shop Catalog");

                var problems = new List<string>();
                Collect(catalog, problems);
                CheckOrphans(catalog, problems);
                CheckAquascapeCoverage(catalog, problems);
                Require(problems.Count == 0, "商店資料有誤：\n  " + string.Join("\n  ", problems));

                foreach (var p in catalog.Products)
                    Require(catalog.TryGet(p.Id, out var found) && found == p, $"以 id 查不到商品 {p.Id}");
                Require(!catalog.TryGet("fish.not_exist", out _) && !catalog.TryGet(null, out _), "不存在的 id 應查不到");

                var detected = ValidateDetection(temporary);
                var transactions = ValidateTransactions(catalog);
                var equipment = ValidateEquipment(catalog, temporary);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                Require(economy != null && economy.StartingMoney > 0, "找不到經濟參數，請重新執行 Build Shop Catalog");

                var counts = new int[Enum.GetValues(typeof(ProductCategory)).Length];
                foreach (var p in catalog.Products) counts[(int)p.Category]++;
                Debug.Log($"[AQ-106] 商店資料驗證通過：{catalog.Products.Count} 項商品（活體 {counts[0]}、水草 {counts[1]}、設備 {counts[2]}、造景材料 {counts[3]}、耗材 {counts[4]}），" +
                          $"id 格式與唯一、分類與引用一致、價格與數量有效、設備等級不重複、Data/Shop/ 沒有目錄外的商品、造景目錄全部有對應商品、以 id 查詢正確；" +
                          $"刻意寫錯的 {detected} 種情況都被抓到。");
                Debug.Log($"[AQ-107] 金錢與庫存驗證通過（起始金錢 {economy.StartingMoney}）：{transactions}");
                Debug.Log($"[AQ-114] 設備驗證通過：{equipment}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                foreach (var o in temporary) Object.DestroyImmediate(o);
            }
        }

        /// <summary>逐項檢查目錄，問題寫入 problems。檢查序列化的原始欄位，才抓得到分類以外殘留的引用。</summary>
        internal static void Collect(ShopCatalog catalog, List<string> problems)
        {
            var ids = new HashSet<string>();
            var equipment = new HashSet<(EquipmentKind, int)>();
            for (var i = 0; i < catalog.Products.Count; i++)
            {
                var product = catalog.Products[i];
                if (product == null)
                {
                    problems.Add($"目錄第 {i} 項是空的");
                    continue;
                }
                var label = $"{product.name}（{product.Id}）";
                if (!ProductDefinition.IsValidId(product.Id)) problems.Add($"{label}：id 格式不正確");
                else if (!ids.Add(product.Id)) problems.Add($"{label}：id 重複");
                if (string.IsNullOrWhiteSpace(product.DisplayName)) problems.Add($"{label}：沒有顯示名稱");

                var serialized = new SerializedObject(product);
                if (serialized.FindProperty("price").intValue <= 0) problems.Add($"{label}：價格必須大於零");
                if (serialized.FindProperty("quantityPerPurchase").intValue < 1) problems.Add($"{label}：每次購買的數量至少 1");
                var max = serialized.FindProperty("maxOwned").intValue;
                if (max > 0 && max < product.QuantityPerPurchase) problems.Add($"{label}：擁有上限小於一次購買的數量，永遠買不了");

                var fish = serialized.FindProperty("fish").objectReferenceValue as FishProfile;
                var plant = serialized.FindProperty("plant").objectReferenceValue as PlantProfile;
                var variants = serialized.FindProperty("hardscapeVariants");
                var category = product.Category;
                if ((category == ProductCategory.Livestock) != (fish != null))
                    problems.Add(category == ProductCategory.Livestock ? $"{label}：活體沒有引用 FishProfile" : $"{label}：非活體卻引用了 FishProfile");
                if ((category == ProductCategory.Plant) != (plant != null))
                    problems.Add(category == ProductCategory.Plant ? $"{label}：水草沒有引用 PlantProfile" : $"{label}：非水草卻引用了 PlantProfile");
                if ((category == ProductCategory.Hardscape) != (variants.arraySize > 0))
                    problems.Add(category == ProductCategory.Hardscape ? $"{label}：造景材料沒有任何造形" : $"{label}：非造景材料卻引用了造形");
                for (var v = 0; v < variants.arraySize; v++)
                    if (variants.GetArrayElementAtIndex(v).objectReferenceValue == null)
                        problems.Add($"{label}：第 {v} 個造形是空的");
                if (category == ProductCategory.Equipment)
                {
                    if (max != 1) problems.Add($"{label}：設備的擁有上限應為 1");
                    if (!equipment.Add((product.Equipment, product.EquipmentTier)))
                        problems.Add($"{label}：{product.Equipment} 等級 {product.EquipmentTier} 重複");
                }
            }
        }

        /// <summary>Data/Shop/ 下的商品都要在目錄中，否則商店看不到、存檔也查不回來。</summary>
        private static void CheckOrphans(ShopCatalog catalog, List<string> problems)
        {
            var listed = new HashSet<ProductDefinition>(catalog.Products);
            foreach (var guid in AssetDatabase.FindAssets("t:ProductDefinition", new[] { BuildShopCatalog.DataFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/")) continue;
                var product = AssetDatabase.LoadAssetAtPath<ProductDefinition>(path);
                if (product != null && !listed.Contains(product)) problems.Add($"{path} 不在商店目錄中");
            }
        }

        /// <summary>造景目錄的每個造景物與水草都要有商品可買（AQ-109 的調色盤依庫存過濾）。</summary>
        private static void CheckAquascapeCoverage(ShopCatalog catalog, List<string> problems)
        {
            var aquascape = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
            if (aquascape == null)
            {
                problems.Add("找不到造景目錄，請先執行 Build Aquascape Assets");
                return;
            }
            var hardscape = new HashSet<HardscapeProfile>();
            var plants = new HashSet<PlantProfile>();
            foreach (var p in catalog.Products)
            {
                if (p == null) continue;
                foreach (var h in p.HardscapeVariants) hardscape.Add(h);
                if (p.Plant != null) plants.Add(p.Plant);
            }
            foreach (var h in aquascape.Hardscape)
                if (h != null && !hardscape.Contains(h)) problems.Add($"造景物 {h.name} 沒有對應的商品");
            foreach (var p in aquascape.Plants)
                if (p != null && !plants.Contains(p)) problems.Add($"水草 {p.name} 沒有對應的商品");
        }

        /// <summary>刻意寫錯的暫存商品，每種錯誤都要被 Collect 抓到。回傳檢查的情況數。</summary>
        private static int ValidateDetection(List<Object> temporary)
        {
            var fish = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            var plant = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
            Require(fish != null && plant != null, "找不到示範的魚或水草資料");

            Action<SerializedObject> toEquipment = s =>
            {
                s.FindProperty("category").enumValueIndex = (int)ProductCategory.Equipment;
                s.FindProperty("fish").objectReferenceValue = null;
                s.FindProperty("maxOwned").intValue = 1;
            };
            var cases = new (string expect, Action<ProductDefinition> setup, bool equipmentBaseline)[]
            {
                ("id 格式不正確", p => Edit(p, s => s.FindProperty("id").stringValue = "Fish Neon"), false),
                ("id 重複", p => Edit(p, s => s.FindProperty("id").stringValue = "dup.id"), false),
                // Inspector／SerializedObject 寫入會經過 OnValidate 夾到 1；這裡模擬手改 YAML，直接寫欄位。
                ("價格必須大於零", p => typeof(ProductDefinition)
                    .GetField("price", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(p, 0), false),
                ("永遠買不了", p => Edit(p, s => { s.FindProperty("maxOwned").intValue = 2; s.FindProperty("quantityPerPurchase").intValue = 5; }), false),
                ("活體沒有引用 FishProfile", p => Edit(p, s => s.FindProperty("fish").objectReferenceValue = null), false),
                ("非水草卻引用了 PlantProfile", p => Edit(p, s => s.FindProperty("plant").objectReferenceValue = plant), false),
                ("造景材料沒有任何造形", p => Edit(p, s => s.FindProperty("category").enumValueIndex = (int)ProductCategory.Hardscape), false),
                ("等級 1 重複", p => Edit(p, toEquipment), true),
            };

            foreach (var (expect, setup, equipmentBaseline) in cases)
            {
                // 每種情況一個兩項的目錄：第一項是正確的活體（或同等級的設備），第二項套上錯誤。
                var baseline = CreateProduct(temporary, "dup.id", fish);
                if (equipmentBaseline) Edit(baseline, toEquipment);
                var broken = CreateProduct(temporary, "broken.item", fish);
                setup(broken);

                var catalog = ScriptableObject.CreateInstance<ShopCatalog>();
                temporary.Add(catalog);
                var list = new SerializedObject(catalog);
                var products = list.FindProperty("products");
                products.arraySize = 2;
                products.GetArrayElementAtIndex(0).objectReferenceValue = baseline;
                products.GetArrayElementAtIndex(1).objectReferenceValue = broken;
                list.ApplyModifiedPropertiesWithoutUndo();

                var problems = new List<string>();
                Collect(catalog, problems);
                Require(problems.Exists(p => p.Contains(expect)), $"刻意寫錯（{expect}）沒有被抓到；實際：{string.Join("；", problems)}");
            }

            // 正確的兩項目錄不應有任何問題，確認上面的錯誤不是誤報。
            var good = ScriptableObject.CreateInstance<ShopCatalog>();
            temporary.Add(good);
            var goodList = new SerializedObject(good);
            var goodProducts = goodList.FindProperty("products");
            goodProducts.arraySize = 2;
            goodProducts.GetArrayElementAtIndex(0).objectReferenceValue = CreateProduct(temporary, "fish.a", fish);
            goodProducts.GetArrayElementAtIndex(1).objectReferenceValue = CreateProduct(temporary, "fish.b", fish);
            goodList.ApplyModifiedPropertiesWithoutUndo();
            var none = new List<string>();
            Collect(good, none);
            Require(none.Count == 0, "正確的商品被誤報：" + string.Join("；", none));
            return cases.Length;
        }

        /// <summary>
        /// 購買流程（AQ-107）：成功時扣款與加庫存各觸發一次事件；餘額不足、超過上限、重複安裝設備時金錢與庫存都不變、
        /// 不觸發事件；設備升級換下舊的、降級被拒；Check 不改變任何狀態。
        /// </summary>
        private static string ValidateTransactions(ShopCatalog catalog)
        {
            ProductDefinition Get(string id)
            {
                Require(catalog.TryGet(id, out var p), $"目錄缺少 {id}");
                return p;
            }
            var neon = Get("fish.neon_tetra");
            var cory = Get("fish.corydoras");
            var rotala = Get("plant.rotala");
            var filterBasic = Get("equipment.filter_basic");
            var filterCanister = Get("equipment.filter_canister");

            var wallet = new PlayerWallet(1000);
            var inventory = new PlayerInventory();
            var walletEvents = 0;
            var inventoryEvents = 0;
            wallet.Changed += _ => walletEvents++;
            inventory.Changed += (_, _) => inventoryEvents++;

            // 成功：扣款、加庫存，事件各一次。
            var we = walletEvents;
            var ie = inventoryEvents;
            var r = ShopTransaction.TryPurchase(catalog, neon, wallet, inventory);
            Require(r.Succeeded && wallet.Money == 1000 - neon.Price && inventory.Count(neon.Id) == 1, $"買燈科魚失敗：{r.Status}");
            Require(walletEvents - we == 1 && inventoryEvents - ie == 1, $"成功購買的事件次數不對（金錢 {walletEvents - we}、庫存 {inventoryEvents - ie}）");

            // 水草一次得到多叢。
            r = ShopTransaction.TryPurchase(catalog, rotala, wallet, inventory);
            Require(r.Succeeded && inventory.Count(rotala.Id) == rotala.QuantityPerPurchase, $"水草一次應得到 {rotala.QuantityPerPurchase} 叢");

            // Check 不改變狀態。
            var money = wallet.Money;
            we = walletEvents;
            ie = inventoryEvents;
            Require(ShopTransaction.Check(catalog, neon, wallet, inventory).Succeeded, "Check 應回報可以購買");
            Require(wallet.Money == money && inventory.Count(neon.Id) == 1 && walletEvents == we && inventoryEvents == ie, "Check 改變了狀態");

            // 餘額不足：不扣款、不加庫存、不觸發事件。
            var poor = new PlayerWallet(neon.Price - 1);
            var poorEvents = 0;
            poor.Changed += _ => poorEvents++;
            ie = inventoryEvents;
            r = ShopTransaction.TryPurchase(catalog, neon, poor, inventory);
            Require(r.Status == PurchaseStatus.InsufficientFunds && poor.Money == neon.Price - 1 && inventory.Count(neon.Id) == 1 &&
                    poorEvents == 0 && inventoryEvents == ie, $"餘額不足時狀態被改變（{r.Status}）");

            // 擁有上限：鼠魚買到上限後第一次失敗，金錢與庫存不變。
            var rich = new PlayerWallet(1_000_000);
            var store = new PlayerInventory();
            for (var n = 0; n < cory.MaxOwned; n++)
                Require(ShopTransaction.TryPurchase(catalog, cory, rich, store).Succeeded, $"第 {n + 1} 條鼠魚應能購買");
            money = rich.Money;
            r = ShopTransaction.TryPurchase(catalog, cory, rich, store);
            Require(r.Status == PurchaseStatus.LimitReached && rich.Money == money && store.Count(cory.Id) == cory.MaxOwned,
                $"超過上限時狀態被改變（{r.Status}）");

            // 設備：重複安裝被拒；升級換下舊的；降級被拒。
            Require(ShopTransaction.TryPurchase(catalog, filterBasic, rich, store).Succeeded, "外掛過濾器應能購買");
            money = rich.Money;
            r = ShopTransaction.TryPurchase(catalog, filterBasic, rich, store);
            Require(r.Status == PurchaseStatus.AlreadyInstalled && rich.Money == money, "重複安裝應被拒且不扣款");
            r = ShopTransaction.TryPurchase(catalog, filterCanister, rich, store);
            Require(r.Succeeded && r.Replaced == filterBasic && !store.Has(filterBasic.Id) && store.Has(filterCanister.Id) &&
                    rich.Money == money - filterCanister.Price, "升級圓桶過濾器應換下外掛過濾器");
            Require(ShopTransaction.InstalledOfKind(catalog, EquipmentKind.Filter, store) == filterCanister, "安裝中的過濾器應為圓桶");
            money = rich.Money;
            r = ShopTransaction.TryPurchase(catalog, filterBasic, rich, store);
            Require(r.Status == PurchaseStatus.AlreadyInstalled && rich.Money == money && store.Has(filterCanister.Id) && !store.Has(filterBasic.Id),
                "已有更好的過濾器時不應降級");

            // 庫存與錢包的邊界。
            Require(!store.TryRemove(rotala.Id, 1) && store.TryRemove(cory.Id, 2) && store.Count(cory.Id) == cory.MaxOwned - 2, "庫存扣除不正確");
            Require(!rich.TrySpend(-1) && !rich.TrySpend(rich.Money + 1), "錢包應拒絕負數與超額扣款");
            rich.Add(int.MaxValue);
            Require(rich.Money == int.MaxValue, "入帳溢位應夾在上限");
            var cleared = 0;
            store.Changed += (_, n) => { if (n == 0) cleared++; };
            var kinds = store.Items.Count;
            store.Clear();
            Require(store.Items.Count == 0 && cleared == kinds, "清空庫存應逐項通知");

            return $"購買成功扣款 {neon.Price} 並加入庫存，事件各一次；水草一次得到 {rotala.QuantityPerPurchase} 叢；Check 不改變狀態；" +
                   $"餘額不足、超過上限（鼠魚 {cory.MaxOwned} 條）、重複安裝時金錢與庫存不變且不觸發事件；過濾器升級換下舊的、降級被拒；庫存、錢包邊界與清空通知正確";
        }

        /// <summary>
        /// 設備（AQ-114）：新遊戲只有附贈的標準水族燈、沒有過濾器與打氣石（場景物件停用、水質因子為 0）；
        /// 買外掛過濾器後出水口出現、流速與過濾強度對應等級，升級圓桶後再提高；買打氣石後出現並開啟打氣；
        /// 燈具升級提高光照倍率；有過濾器的缸 10 天後比沒有的清。
        /// </summary>
        private static string ValidateEquipment(ShopCatalog catalog, List<Object> temporary)
        {
            var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
            var root = new GameObject("__AQ114Equipment") { hideFlags = HideFlags.HideAndDontSave };
            temporary.Add(root);
            var outlet = new GameObject("FilterOutlet").AddComponent<Aquarium.Water.WaterFlowSource>();
            outlet.transform.SetParent(root.transform, false);
            outlet.Configure(Aquarium.Water.WaterFlowSourceKind.FilterOutlet, 0.16f, 0.05f, 0.8f);
            var stone = new GameObject("AirStone").AddComponent<Aquarium.Water.WaterFlowSource>();
            stone.transform.SetParent(root.transform, false);
            stone.Configure(Aquarium.Water.WaterFlowSourceKind.AirStone, 0.075f, 0.04f, 0.5f);
            var profile = ScriptableObject.CreateInstance<Aquarium.Simulation.WaterQualityProfile>();
            temporary.Add(profile);
            var quality = root.AddComponent<Aquarium.Simulation.WaterQuality>();
            quality.Configure(profile, null, null, null, null, null);
            var game = root.AddComponent<AquariumGame>();
            game.Configure(catalog, economy);
            var controller = root.AddComponent<EquipmentController>();
            controller.Configure(game, quality, null, outlet, stone);
            controller.Bind();

            Require(controller.LightTier == 1 && controller.FilterTier == 0 && !controller.HasAirStone,
                $"新遊戲應只有附贈的標準水族燈（燈 {controller.LightTier}、過濾 {controller.FilterTier}、打氣 {controller.HasAirStone}）");
            Require(!outlet.gameObject.activeSelf && !stone.gameObject.activeSelf, "沒買過濾器與打氣石時場景物件應停用");
            Require(quality.Filtration == 0f && quality.Aeration == 0f && Mathf.Approximately(quality.LightScale, 1f), "新遊戲的水質因子不對");
            Require(outlet.Capture().Speed == 0f, "沒買過濾器時不應有出水水流");

            game.Wallet.Set(100000);
            catalog.TryGet("equipment.filter_basic", out var basic);
            catalog.TryGet("equipment.filter_canister", out var canister);
            catalog.TryGet("equipment.air_stone", out var airStone);
            catalog.TryGet("equipment.light_high", out var highLight);
            // 購買後由庫存事件自動套用。
            Require(game.Purchase(basic).Succeeded, "外掛過濾器購買失敗");
            Require(outlet.gameObject.activeSelf && Mathf.Approximately(outlet.Speed, 0.12f) && Mathf.Approximately(quality.Filtration, 0.55f),
                $"外掛過濾器：出水口應出現、流速 0.12、過濾 0.55（流速 {outlet.Speed}、過濾 {quality.Filtration}）");
            Require(game.Purchase(canister).Succeeded && controller.FilterTier == 2 && Mathf.Approximately(outlet.Speed, 0.18f) &&
                    Mathf.Approximately(quality.Filtration, 1f), "升級圓桶過濾器後流速與過濾應提高");
            Require(game.Purchase(airStone).Succeeded && stone.gameObject.activeSelf && quality.Aeration == 1f, "買打氣石後應出現並開啟打氣");
            Require(game.Purchase(highLight).Succeeded && controller.LightTier == 2 && quality.LightScale > 1.2f, "高演色水族燈應提高光照倍率");

            // 過濾器讓水變清：同樣的負荷，10 天後有過濾器的濁度較低。
            var inputs = new Aquarium.Simulation.WaterQualityInputs { FishLoad = 0.5f, PlantCover = 0.3f, LightScale = 1f };
            var withFilter = inputs;
            withFilter.Filtration = quality.Filtration;
            var a = Aquarium.Simulation.WaterQualityState.Fresh;
            var b = a;
            for (var h = 0; h < 240; h++)
            {
                Aquarium.Simulation.WaterQualityModel.Step(ref a, inputs, profile, 0.5f, 1f);
                Aquarium.Simulation.WaterQualityModel.Step(ref b, withFilter, profile, 0.5f, 1f);
            }
            Require(b.turbidity < a.turbidity * 0.5f, $"有過濾器的缸應明顯較清（{a.turbidity:F3} → {b.turbidity:F3}）");
            return $"新遊戲只有標準水族燈、沒有過濾器與打氣石；外掛過濾器流速 0.12／過濾 0.55，升級圓桶 0.18／1.0；打氣石出現並開啟打氣；" +
                   $"高演色燈光照倍率 {quality.LightScale:F2}；10 天後濁度 無過濾 {a.turbidity:F3} → 圓桶 {b.turbidity:F3}";
        }

        private static ProductDefinition CreateProduct(List<Object> temporary, string id, FishProfile fish)
        {
            var product = ScriptableObject.CreateInstance<ProductDefinition>();
            product.name = id;
            temporary.Add(product);
            var serialized = new SerializedObject(product);
            serialized.FindProperty("id").stringValue = id;
            serialized.FindProperty("displayName").stringValue = id;
            serialized.FindProperty("category").enumValueIndex = (int)ProductCategory.Livestock;
            serialized.FindProperty("fish").objectReferenceValue = fish;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return product;
        }

        private static void Edit(Object target, Action<SerializedObject> edit)
        {
            var serialized = new SerializedObject(target);
            edit(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-106] " + message);
        }
    }
}
