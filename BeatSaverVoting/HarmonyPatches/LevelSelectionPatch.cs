using HarmonyLib;
using UnityEngine;
#if LEGATO_HMUI_ACTIVATION_ENUMS
using BadgeImage = UnityEngine.UI.RawImage;
#else
using BadgeImage = UnityEngine.UI.Image;
#endif

namespace BeatSaverVoting.HarmonyPatches
{
#if LEGATO_EARLY_STANDARD_MAPS
    [HarmonyPatch(typeof(StandardLevelListTableView), nameof(StandardLevelListTableView.CellForRow))]
    internal class LevelListTableCellSetDataFromLevel
    {
        private const string BadgeName = "BeatSaverVotingBadge";

        private static void Postfix(int row, IStandardLevel[] ____levels, HMUI.TableCell __result)
        {
            if (__result == null || ____levels == null || row < 0 || row >= ____levels.Length) return;
            var badge = __result.transform.Find(BadgeName) as RectTransform;
            var hash = ____levels[row] == null ? null : SongCore.Collections.GetCustomLevelHash(____levels[row].levelID);
            var voteStatus = string.IsNullOrEmpty(hash) ? null : Plugin.CurrentVoteStatus(hash);
            if (voteStatus == null)
            {
                if (badge != null) badge.gameObject.SetActive(false);
                return;
            }

            if (badge == null)
            {
                badge = new GameObject(BadgeName, typeof(RectTransform)).GetComponent<RectTransform>();
                badge.gameObject.layer = __result.gameObject.layer;
                badge.SetParent(__result.transform, false);
                badge.anchorMin = badge.anchorMax = new Vector2(1f, 0.5f);
                badge.pivot = new Vector2(1f, 0.5f);
                badge.sizeDelta = new Vector2(3.5f, 7f);
                badge.anchoredPosition = new Vector2(-1f, 0f);
                badge.gameObject.AddComponent<UnityEngine.UI.Image>().preserveAspect = true;
            }

            badge.GetComponent<UnityEngine.UI.Image>().sprite = voteStatus == Plugin.VoteType.Upvote ? Plugin.upvoteIcon : Plugin.downvoteIcon;
            badge.gameObject.SetActive(true);
        }
    }

    [HarmonyPatch(typeof(ResultsViewController), "DidActivate")]
    internal class ResultsViewControllerDidActivate
    {
        private static void Postfix(ResultsViewController __instance) => Plugin.ResultsActivated(__instance);
    }
#else
    [HarmonyPatch(typeof(LevelListTableCell))]
    [HarmonyPatch("SetDataFromLevelAsync", MethodType.Normal)]
    internal class LevelListTableCellSetDataFromLevel
    {
        private static void Postfix(BeatmapLevel __0, bool isFavorite, BadgeImage ____favoritesBadgeImage)
        {
            var hash = SongCore.Collections.GetCustomLevelHash(__0.levelID);
            if (string.IsNullOrEmpty(hash)) return;
            var voteStatus = Plugin.CurrentVoteStatus(hash);

            if (voteStatus == null && !isFavorite)
            {
                return;
            }

            ____favoritesBadgeImage.enabled = true;

            Sprite icon = voteStatus switch
            {
                Plugin.VoteType.Upvote => isFavorite ? Plugin.favoriteUpvoteIcon : Plugin.upvoteIcon,
                Plugin.VoteType.Downvote => isFavorite ? Plugin.favoriteDownvoteIcon : Plugin.downvoteIcon,
                _ => Plugin.favoriteIcon
            };
#if LEGATO_HMUI_ACTIVATION_ENUMS
            ____favoritesBadgeImage.texture = icon.texture;
#else
            ____favoritesBadgeImage.sprite = icon;
#endif

            if (____favoritesBadgeImage.rectTransform.sizeDelta.x < 3.5f)
            {
                ____favoritesBadgeImage.rectTransform.sizeDelta = new Vector2(3.5f, 7);
                var transform = ____favoritesBadgeImage.transform;
                var position = transform.localPosition;
                position = new Vector3(position.x + 1.0f, position.y, position.z);
                transform.localPosition = position;
            }
        }
    }
#endif
}
