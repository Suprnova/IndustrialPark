using System;
using System.Collections.Generic;

namespace IndustrialPark.Randomizer;

public partial class RandomizerSettings
{
    private static bool StringArraysEqual(string[] left, string[] right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left == null || right == null || left.Length != right.Length)
            return false;

        for (int i = 0; i < left.Length; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    public bool Equals(RandomizerSettings settings)
    {
        if (ReferenceEquals(this, settings))
            return true;
        if (settings is null)
            return false;

        return StringArraysEqual(skipFiles, settings.skipFiles) &&
               Pickups == settings.Pickups &&
               Disco_Floors == settings.Disco_Floors &&
               Music == settings.Music &&
               FloatingBlockChallenge == settings.FloatingBlockChallenge &&
               Cameras == settings.Cameras &&
               Textures == settings.Textures &&
               Textures_Special == settings.Textures_Special &&
               Sounds == settings.Sounds &&
               Mix_Sound_Types == settings.Mix_Sound_Types &&
               PlayerSounds == settings.PlayerSounds &&
               Food == settings.Food &&
               Power_Up_Levels_Scooby == settings.Power_Up_Levels_Scooby &&
               Include_MonsterTokens == settings.Include_MonsterTokens &&
               Include_GumSoap_Upgrades == settings.Include_GumSoap_Upgrades &&
               EqualityComparer<PowerupPoolScooby>.Default.Equals(Power_Up_Pool_Scooby, settings.Power_Up_Pool_Scooby) &&
               Unlock_Groundskeeper == settings.Unlock_Groundskeeper &&
               Skip_Springs == settings.Skip_Springs &&
               Skip_Slippers_Lampshade == settings.Skip_Slippers_Lampshade &&
               Power_Up_Levels_Scooby_Hints == settings.Power_Up_Levels_Scooby_Hints &&
               BoulderSettings == settings.BoulderSettings &&
               boulderMin == settings.boulderMin &&
               boulderMax == settings.boulderMax &&
               Warps == settings.Warps &&
               StringArraysEqual(skipFilesWarps, settings.skipFilesWarps) &&
               Tiki_Types == settings.Tiki_Types &&
               Tiki_Models == settings.Tiki_Models &&
               Tiki_Allow_Any_Type == settings.Tiki_Allow_Any_Type &&
               EqualityComparer<TikiProbabilities>.Default.Equals(TikiProbabilities, settings.TikiProbabilities) &&
               Enemy_Types == settings.Enemy_Types &&
               Enemies_Allow_Any_Type == settings.Enemies_Allow_Any_Type &&
               EqualityComparer<EnemyProbabilities>.Default.Equals(EnemyProbabilities, settings.EnemyProbabilities) &&
               EqualityComparer<EnemyProbabilitiesMovie>.Default.Equals(EnemyProbabilitiesMovie, settings.EnemyProbabilitiesMovie) &&
               MovePoint_Radius == settings.MovePoint_Radius &&
               mvptMin == settings.mvptMin &&
               mvptMax == settings.mvptMax &&
               PlatformSpeed == settings.PlatformSpeed &&
               speedMin == settings.speedMin &&
               speedMax == settings.speedMax &&
               Markers == settings.Markers &&
               Pointers == settings.Pointers &&
               Teleport_Box_Positions == settings.Teleport_Box_Positions &&
               Timers == settings.Timers &&
               timerMin == settings.timerMin &&
               timerMax == settings.timerMax &&
               Set_Scale == settings.Set_Scale &&
               scaleFactorX == settings.scaleFactorX &&
               scaleFactorY == settings.scaleFactorY &&
               scaleFactorZ == settings.scaleFactorZ &&
               Scale_Of_Things == settings.Scale_Of_Things &&
               scaleMin == settings.scaleMin &&
               scaleMax == settings.scaleMax &&
               RingSizes == settings.RingSizes &&
               ringScaleMin == settings.ringScaleMin &&
               ringScaleMax == settings.ringScaleMax &&
               Shiny_Object_Gates == settings.Shiny_Object_Gates &&
               shinyReqMin == settings.shinyReqMin &&
               shinyReqMax == settings.shinyReqMax &&
               SnackGates == settings.SnackGates &&
               snackReqMin == settings.snackReqMin &&
               snackReqMax == settings.snackReqMax &&
               Spatula_Gates == settings.Spatula_Gates &&
               spatReqMin == settings.spatReqMin &&
               spatReqMax == settings.spatReqMax &&
               CombatArenaCounts == settings.CombatArenaCounts &&
               combatMin == settings.combatMin &&
               combatMax == settings.combatMax &&
               Texture_Animations == settings.Texture_Animations &&
               surfMin == settings.surfMin &&
               surfMax == settings.surfMax &&
               Colors == settings.Colors &&
               VertexColors == settings.VertexColors &&
               brightColors == settings.brightColors &&
               strongColors == settings.strongColors &&
               PlayerCharacters == settings.PlayerCharacters &&
               UnlockCharacters == settings.UnlockCharacters &&
               RandomCharacters == settings.RandomCharacters &&
               cheatInvincible == settings.cheatInvincible &&
               EqualityComparer<PowerupCheatsBFBB>.Default.Equals(PowerupCheatsBFBB, settings.PowerupCheatsBFBB) &&
               EqualityComparer<PowerupCheatsScooby>.Default.Equals(PowerupCheatsScooby, settings.PowerupCheatsScooby) &&
               EqualityComparer<PowerupCheatsMovie>.Default.Equals(PowerupCheatsMovie, settings.PowerupCheatsMovie) &&
               bootLevelMode == settings.bootLevelMode &&
               string.Equals(BootLevel, settings.BootLevel, StringComparison.Ordinal) &&
               dontShowMenuOnBoot == settings.dontShowMenuOnBoot &&
               allMenuWarpsHB01 == settings.allMenuWarpsHB01 &&
               restoreRobotLaugh == settings.restoreRobotLaugh &&
               widescreen == settings.widescreen &&
               disableCutscenes == settings.disableCutscenes &&
               disableFlythroughs == settings.disableFlythroughs &&
               skipSpatulaAnims == settings.skipSpatulaAnims &&
               openTeleportBoxes == settings.openTeleportBoxes &&
               spatReqChum == settings.spatReqChum &&
               invisibleLevel == settings.invisibleLevel &&
               invisibleObjects == settings.invisibleObjects &&
               bootHipLodtMulti == settings.bootHipLodtMulti &&
               lodtValue == settings.lodtValue &&
               Hedge1_UnlockGate == settings.Hedge1_UnlockGate &&
               DontLookDown_Softlock == settings.DontLookDown_Softlock &&
               Cellar1_UnlockDoor == settings.Cellar1_UnlockDoor &&
               Wreck1_Softlock == settings.Wreck1_Softlock &&
               Redbeard_Softlock == settings.Redbeard_Softlock &&
               Aghast1_PlungersWork == settings.Aghast1_PlungersWork;
    }

    public override bool Equals(object obj) => Equals(obj as RandomizerSettings);

    public uint ComputeDeterministicHash()
    {
        var hash = DeterministicHashWriter.Create();
        hash.Add(skipFiles);
        hash.Add(Pickups);
        hash.Add(Disco_Floors);
        hash.Add(Music);
        hash.Add(FloatingBlockChallenge);
        hash.Add(Cameras);
        hash.Add(Textures);
        hash.Add(Textures_Special);
        hash.Add(Sounds);
        hash.Add(Mix_Sound_Types);
        hash.Add(PlayerSounds);
        hash.Add(Food);
        hash.Add(Power_Up_Levels_Scooby);
        hash.Add(Include_MonsterTokens);
        hash.Add(Include_GumSoap_Upgrades);
        hash.Add(Power_Up_Pool_Scooby);
        hash.Add(Unlock_Groundskeeper);
        hash.Add(Skip_Springs);
        hash.Add(Skip_Slippers_Lampshade);
        hash.Add(Power_Up_Levels_Scooby_Hints);
        hash.Add(BoulderSettings);
        hash.Add(boulderMin);
        hash.Add(boulderMax);
        hash.Add(Warps);
        hash.Add(skipFilesWarps);
        hash.Add(Tiki_Types);
        hash.Add(Tiki_Models);
        hash.Add(Tiki_Allow_Any_Type);
        hash.Add(TikiProbabilities);
        hash.Add(Enemy_Types);
        hash.Add(Enemies_Allow_Any_Type);
        hash.Add(EnemyProbabilities);
        hash.Add(EnemyProbabilitiesMovie);
        hash.Add(MovePoint_Radius);
        hash.Add(mvptMin);
        hash.Add(mvptMax);
        hash.Add(PlatformSpeed);
        hash.Add(speedMin);
        hash.Add(speedMax);
        hash.Add(Markers);
        hash.Add(Pointers);
        hash.Add(Teleport_Box_Positions);
        hash.Add(Timers);
        hash.Add(timerMin);
        hash.Add(timerMax);
        hash.Add(Set_Scale);
        hash.Add(scaleFactorX);
        hash.Add(scaleFactorY);
        hash.Add(scaleFactorZ);
        hash.Add(Scale_Of_Things);
        hash.Add(scaleMin);
        hash.Add(scaleMax);
        hash.Add(RingSizes);
        hash.Add(ringScaleMin);
        hash.Add(ringScaleMax);
        hash.Add(Shiny_Object_Gates);
        hash.Add(shinyReqMin);
        hash.Add(shinyReqMax);
        hash.Add(SnackGates);
        hash.Add(snackReqMin);
        hash.Add(snackReqMax);
        hash.Add(Spatula_Gates);
        hash.Add(spatReqMin);
        hash.Add(spatReqMax);
        hash.Add(CombatArenaCounts);
        hash.Add(combatMin);
        hash.Add(combatMax);
        hash.Add(Texture_Animations);
        hash.Add(surfMin);
        hash.Add(surfMax);
        hash.Add(Colors);
        hash.Add(VertexColors);
        hash.Add(brightColors);
        hash.Add(strongColors);
        hash.Add(PlayerCharacters);
        hash.Add(UnlockCharacters);
        hash.Add(RandomCharacters);
        hash.Add(cheatInvincible);
        hash.Add(PowerupCheatsBFBB);
        hash.Add(PowerupCheatsScooby);
        hash.Add(PowerupCheatsMovie);
        hash.Add((int)bootLevelMode);
        hash.Add(BootLevel);
        hash.Add(dontShowMenuOnBoot);
        hash.Add(allMenuWarpsHB01);
        hash.Add(restoreRobotLaugh);
        hash.Add(widescreen);
        hash.Add(disableCutscenes);
        hash.Add(disableFlythroughs);
        hash.Add(skipSpatulaAnims);
        hash.Add(openTeleportBoxes);
        hash.Add(spatReqChum);
        hash.Add(invisibleLevel);
        hash.Add(invisibleObjects);
        hash.Add(bootHipLodtMulti);
        hash.Add(lodtValue);
        hash.Add(Hedge1_UnlockGate);
        hash.Add(DontLookDown_Softlock);
        hash.Add(Cellar1_UnlockDoor);
        hash.Add(Wreck1_Softlock);
        hash.Add(Redbeard_Softlock);
        hash.Add(Aghast1_PlungersWork);
        return hash.ToUInt32();
    }

    public override int GetHashCode() => unchecked((int)ComputeDeterministicHash());
}
