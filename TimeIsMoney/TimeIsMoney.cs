using BepInEx;
using BepInEx.Configuration;
using HG;
using R2API;
using RoR2;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace TimeIsMoney
{
    // This is an example plugin that can be put in
    // BepInEx/plugins/ExamplePlugin/ExamplePlugin.dll to test out.
    // It's a small plugin that adds a relatively simple item to the game,
    // and gives you that item whenever you press F2.

    // This attribute specifies that we have a dependency on a given BepInEx Plugin,
    // We need the R2API ItemAPI dependency because we are using for adding our item to the game.
    // You don't need this if you're not using R2API in your plugin,
    // it's just to tell BepInEx to initialize R2API before this plugin so it's safe to use R2API.
    [BepInDependency(ItemAPI.PluginGUID)]

    // This one is because we use a .language file for language tokens
    // More info in https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/Assets/Localization/
    [BepInDependency(LanguageAPI.PluginGUID)]

    // This attribute is required, and lists metadata for your plugin.
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]

    // This is the main declaration of our plugin class.
    // BepInEx searches for all classes inheriting from BaseUnityPlugin to initialize on startup.
    // BaseUnityPlugin itself inherits from MonoBehaviour,
    // so you can use this as a reference for what you can declare and use in your plugin class
    // More information in the Unity Docs: https://docs.unity3d.com/ScriptReference/MonoBehaviour.html
    public class TimeIsMoney : BaseUnityPlugin
    {
        // The Plugin GUID should be a unique ID for this plugin,
        // which is human readable (as it is used in places like the config).
        // If we see this PluginGUID as it is on thunderstore,
        // we will deprecate this mod.
        // Change the PluginAuthor and the PluginName !
        public const string PluginGUID = PluginAuthor + "." + PluginName;
        public const string PluginAuthor = "waterdude551";
        public const string PluginName = "TimeIsMoney";
        public const string PluginVersion = "1.0.0";

        public static ConfigEntry<uint> moneyPerMinute { get; set; }
        private float moneyPerSecond;
        private bool usingTimeToBuy = false;
        float moneyPaidAsTime;
        float stageDifficultyCoefficient;

        private void Awake()
        {
            moneyPerMinute = Config.Bind("Scaling", "Base Money per Minute", 60u, "How much money one minute on the timer is worth. Default is 60, meaning spending $1 adds 1 second to the timer. Higher values mean adding less time per dollar.");
            moneyPerSecond = 60f / moneyPerMinute.Value;
            usingTimeToBuy = false;
        }

        private void OnEnable()
        {
            On.RoR2.PurchaseInteraction.OnInteractionBegin += OnPurchaseInteractionOnInteractionBegin;
            On.RoR2.PurchaseInteraction.CanBeAffordedByInteractor += OnCanBeAffordedByInteractor;
            On.RoR2.PurchaseInteraction.UpdateHologramContent += OnPurchaseInteractionUpdateHologramContent;
            On.RoR2.CostTypeDef.BuildCostStringStyled += OnCostTypeDefBuildCostStringStyled;
            On.RoR2.Run.BeginStage += OnRunBeginStage;
            On.RoR2.UI.PingIndicator.RebuildPing += OnPingIndicatorRebuildPing;
        }

        private void OnDisable()
        {
            On.RoR2.PurchaseInteraction.OnInteractionBegin -= OnPurchaseInteractionOnInteractionBegin;
            On.RoR2.PurchaseInteraction.CanBeAffordedByInteractor -= OnCanBeAffordedByInteractor;
            On.RoR2.PurchaseInteraction.UpdateHologramContent -= OnPurchaseInteractionUpdateHologramContent;
            On.RoR2.CostTypeDef.BuildCostStringStyled -= OnCostTypeDefBuildCostStringStyled;
            On.RoR2.Run.BeginStage -= OnRunBeginStage;
            On.RoR2.UI.PingIndicator.RebuildPing -= OnPingIndicatorRebuildPing;

        }

        private void OnPurchaseInteractionOnInteractionBegin(On.RoR2.PurchaseInteraction.orig_OnInteractionBegin orig, RoR2.PurchaseInteraction self, Interactor activator)
        {
            CharacterMaster component = activator.GetComponent<CharacterBody>().AsValidOrNull()?.master;

            if (usingTimeToBuy)
            {
                moneyPaidAsTime = self.cost - component.money;
                if (moneyPaidAsTime <= 0)
                {
                    usingTimeToBuy = false;
                }
            }
            orig(self, activator); 
            
            if (usingTimeToBuy)
            {
                component.money = 0;
                moneyPaidAsTime = NormalizeMoneyWithDifficulty((uint) moneyPaidAsTime, stageDifficultyCoefficient);
                Run.instance.SetRunStopwatch(Run.instance.GetRunStopwatch() + moneyPaidAsTime * moneyPerSecond);
                usingTimeToBuy = false;
            }
        }

        private bool OnCanBeAffordedByInteractor(On.RoR2.PurchaseInteraction.orig_CanBeAffordedByInteractor orig, RoR2.PurchaseInteraction self, Interactor activator)
        {
            // self.UpdateHologramContent()
            if (self.costType == CostTypeIndex.Money && !orig(self, activator))
            {
                UpdateUsingTimeToBuy(self.viewerBody, self.cost);
                return true; // can always afford to exchange time for money
            }
            else
            {
                usingTimeToBuy = false;
                return orig(self, activator);
            }
        }

        private void OnPurchaseInteractionUpdateHologramContent(On.RoR2.PurchaseInteraction.orig_UpdateHologramContent orig, PurchaseInteraction self, GameObject hologramContentObject, Transform viewer)
        {
            if (self.costType == CostTypeIndex.Money && self.viewerBody)
            {
                UpdateUsingTimeToBuy(self.viewerBody, self.cost);
            }
            orig(self, hologramContentObject, viewer);

            if (usingTimeToBuy && self.viewerBody && hologramContentObject.TryGetComponent<CostHologramContent>(out var component))
            {
                component.displayValue = System.Convert.ToInt32(self.viewerBody.master.money);
            }
        }
        
        // runs on fixed update when hologram's displayvalue changes
        // hook for method that mutates stringbuilder into the cost
        private void OnCostTypeDefBuildCostStringStyled(On.RoR2.CostTypeDef.orig_BuildCostStringStyled orig, CostTypeDef self, int cost, StringBuilder stringBuilder, bool forWorldDisplay, bool includeColor = true)
        {
            orig(self, cost, stringBuilder, forWorldDisplay, includeColor);

            if (!usingTimeToBuy)
            {
                return;
            } else if (self.costTypeIndex == CostTypeIndex.Money) {
                stringBuilder.Append(", " + (int)(moneyPaidAsTime * moneyPerSecond) + "s");
            }
        }

        private void OnRunBeginStage(On.RoR2.Run.orig_BeginStage orig, Run self)
        {
            orig(self);
            stageDifficultyCoefficient = Run.instance.difficultyCoefficient;
        }

        private void OnPingIndicatorRebuildPing(On.RoR2.UI.PingIndicator.orig_RebuildPing orig, RoR2.UI.PingIndicator self)
        {
            //if (self.pingTarget
            //    && self.pingTarget.TryGetComponent<PurchaseInteraction>(out PurchaseInteraction component)
            //    && component.costType == CostTypeIndex.Money
            //    && self.pingOwner
            //    && self.pingOwner.TryGetComponent<CharacterBody>(out CharacterBody component2))
            //{
            //    UpdateUsingTimeToBuy(component2, component.cost);
            //}
            orig(self);
            if (self.pingTargetPurchaseInteraction != null && self.pingOwner.TryGetComponent<CharacterMaster>(out CharacterMaster master))
            {
                UpdateUsingTimeToBuy(master, self.pingTargetPurchaseInteraction.cost);
            }
        }

        private int NormalizeMoneyWithDifficulty(uint scaledCost, float difficultyCoefficient)
        {
            // difficulty scaled money = ((float)baseCost * Mathf.Pow(difficultyCoefficient, 1.25f)); dc^1.25 * bc
            // invert: cost/dc^1.25f
            return (int)((float)scaledCost / Mathf.Pow(difficultyCoefficient, 1.25f));
        }

        private void UpdateUsingTimeToBuy(CharacterBody body, int cost)
        {
            if (body == null) return;
            if (System.Convert.ToInt32(body.master.money) < cost)
            {
                moneyPaidAsTime = NormalizeMoneyWithDifficulty((System.Convert.ToUInt32(cost) - body.master.money), stageDifficultyCoefficient);
                usingTimeToBuy = true;
            } else
            {
                moneyPaidAsTime = 0;
                usingTimeToBuy = false;
            }
        }
        private void UpdateUsingTimeToBuy(CharacterMaster master, int cost)
        {
            if (master == null) return;
            if (System.Convert.ToInt32(master.money) < cost)
            {
                moneyPaidAsTime = NormalizeMoneyWithDifficulty((System.Convert.ToUInt32(cost) - master.money), stageDifficultyCoefficient);
                usingTimeToBuy = true;
            } else
            {
                moneyPaidAsTime = 0;
                usingTimeToBuy = false;
            }
        }
    }
}
