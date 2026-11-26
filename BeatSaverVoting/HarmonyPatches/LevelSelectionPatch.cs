using HarmonyLib;
using UnityEngine;
#if LEGATO_HMUI_ACTIVATION_ENUMS
using BadgeImage = UnityEngine.UI.RawImage;
#else
using BadgeImage = UnityEngine.UI.Image;
#endif

namespace BeatSaverVoting.HarmonyPatches
{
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
}
