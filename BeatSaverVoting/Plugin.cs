using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using BS_Utils.Utilities;
using HarmonyLib;
using IPA;
using IPA.Utilities;
using IPALogger = IPA.Logging.Logger;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;

namespace BeatSaverVoting
{
    public delegate void VoteCallback(string hash, bool success, bool userDirection, int newTotal);

    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        private sealed class CoroutineRunner : MonoBehaviour
        {
        }

        private static readonly UI.VotingUI VotingView = new UI.VotingUI();
        private static Harmony _harmony;
        private static CoroutineRunner _coroutineRunner;

        public enum VoteType { Upvote, Downvote };

        public struct SongVote
        {
            public string hash;
            [JsonConverter(typeof(StringEnumConverter))]
            public VoteType voteType;

            public SongVote(string hash, VoteType voteType)
            {
                this.hash = hash;
                this.voteType = voteType;
            }
        }

        public static void VoteForSong(string hash, VoteType type, VoteCallback callback)
        {
            VotingView.VoteForSong(hash, type == VoteType.Upvote, callback);
        }

        public static VoteType? CurrentVoteStatus(string hash)
        {
            return votedSongs.TryGetValue(hash, out var vote) ? vote.voteType : (VoteType?) null;
        }

        internal const string BeatsaverURL = "https://api.beatsaver.com";
        private static readonly string VotedSongsPath = $"{Environment.CurrentDirectory}/UserData/votedSongs.json";
        private static readonly object VoteFileLock = new object();
        private static bool _voteHistoryLoaded;
        private static bool _preserveMalformedHistory;
        internal static Dictionary<string, SongVote> votedSongs = new Dictionary<string, SongVote>(StringComparer.OrdinalIgnoreCase);

        internal static HMUI.TableView tableView;
        internal static Sprite favoriteIcon;
        internal static Sprite favoriteUpvoteIcon;
        internal static Sprite favoriteDownvoteIcon;
        internal static Sprite upvoteIcon;
        internal static Sprite downvoteIcon;

        [OnStart]
        public async Task OnApplicationStart()
        {
            LoadVotes();

            BSEvents.lateMenuSceneLoadedFresh += BSEvents_menuSceneLoadedFresh;
            BSEvents.gameSceneLoaded += BSEvents_gameSceneLoaded;

            favoriteIcon = await BeatSaberMarkupLanguage.Utilities.LoadSpriteFromAssemblyAsync("BeatSaverVoting.Icons.Favorite.png");
            favoriteUpvoteIcon = await BeatSaberMarkupLanguage.Utilities.LoadSpriteFromAssemblyAsync("BeatSaverVoting.Icons.FavoriteUpvote.png");
            favoriteDownvoteIcon = await BeatSaberMarkupLanguage.Utilities.LoadSpriteFromAssemblyAsync("BeatSaverVoting.Icons.FavoriteDownvote.png");
            upvoteIcon = await BeatSaberMarkupLanguage.Utilities.LoadSpriteFromAssemblyAsync("BeatSaverVoting.Icons.Upvote.png");
            downvoteIcon = await BeatSaberMarkupLanguage.Utilities.LoadSpriteFromAssemblyAsync("BeatSaverVoting.Icons.Downvote.png");

            _harmony = new Harmony("com.kyle1413.BeatSaber.BeatSaverVoting");
            _harmony.PatchAll(Assembly.GetExecutingAssembly());
        }

        [OnExit]
        public void OnEnd()
        {
            _harmony.UnpatchSelf();
            if (_coroutineRunner != null)
            {
                UnityEngine.Object.Destroy(_coroutineRunner.gameObject);
                _coroutineRunner = null;
            }
        }

        private static void BSEvents_gameSceneLoaded()
        {
            var data = BS_Utils.Plugin.LevelData.GameplayCoreSceneSetupData;
            VotingView.lastSong = data == null ? null : Legato.Gameplay.GameplaySceneAccess.Level(data);
        }

#if LEGATO_EARLY_STANDARD_MAPS
        internal static void ResultsActivated(ResultsViewController view) => VotingView.ResultsActivated(view);

        private static void BSEvents_menuSceneLoadedFresh(GameSceneSetupData data)
#else
        private static void BSEvents_menuSceneLoadedFresh(ScenesTransitionSetupData data)
#endif
        {
            if (_coroutineRunner == null)
            {
                var gameObject = new GameObject("BeatSaverVotingCoroutineRunner");
                UnityEngine.Object.DontDestroyOnLoad(gameObject);
                _coroutineRunner = gameObject.AddComponent<CoroutineRunner>();
            }

            _coroutineRunner.StartCoroutine(SetupAfterMenuSceneLoad());
        }

        private static IEnumerator SetupAfterMenuSceneLoad()
        {
            for (var frame = 0; frame < 120; frame++)
            {
                if (frame % 5 == 0 && VotingView.Setup())
                {
#if LEGATO_EARLY_STANDARD_MAPS
                    var tableViewController = Resources.FindObjectsOfTypeAll<StandardLevelListTableView>().FirstOrDefault(view => view.gameObject.scene.IsValid());
                    if (tableViewController != null)
                    {
                        tableView = tableViewController.GetField<HMUI.TableView, StandardLevelListTableView>("_tableView");
                    }
#else
                    var tableViewController = Resources.FindObjectsOfTypeAll<LevelCollectionTableView>().FirstOrDefault();
                    if (tableViewController != null)
                    {
                        tableView = tableViewController.GetField<HMUI.TableView, LevelCollectionTableView>("_tableView");
                    }
#endif

                    yield break;
                }

                yield return null;
            }

            Utilities.Logging.log.Warn("BeatSaver voting UI did not become ready after menu scene load.");
        }

        [Init]
        public void Init(IPALogger pluginLogger)
        {
            Utilities.Logging.log = pluginLogger;
        }

        private static Dictionary<string, SongVote> ReadVotes(string path)
        {
            return JsonConvert.DeserializeObject<Dictionary<string, SongVote>>(File.ReadAllText(path, Encoding.UTF8))
                ?? throw new JsonSerializationException("Vote history must contain a JSON object.");
        }

        private static void LoadVotes()
        {
            lock (VoteFileLock)
            {
                Dictionary<string, SongVote> loaded;
                var recover = false;
                try
                {
                    loaded = ReadVotes(VotedSongsPath);
                }
                catch (IOException exception) when (exception is FileNotFoundException || exception is DirectoryNotFoundException)
                {
                    loaded = null;
                    recover = true;
                }
                catch (JsonException exception)
                {
                    loaded = null;
                    recover = true;
                    _preserveMalformedHistory = true;
                    Utilities.Logging.log.Warn($"Vote history '{VotedSongsPath}' is damaged; the original will be preserved during recovery. {exception.Message}");
                }
                catch (Exception exception)
                {
                    Utilities.Logging.log.Error($"Cannot read vote history '{VotedSongsPath}'. Voting can continue, but history writes are disabled for this session to protect the existing file. {exception}");
                    return;
                }

                if (recover)
                {
                    var backupPath = VotedSongsPath + ".bak";
                    try
                    {
                        loaded = ReadVotes(backupPath);
                        Utilities.Logging.log.Warn($"Recovered vote history from '{backupPath}'.");
                    }
                    catch (IOException exception) when (exception is FileNotFoundException || exception is DirectoryNotFoundException)
                    {
                    }
                    catch (JsonException exception)
                    {
                        Utilities.Logging.log.Warn($"Cannot recover vote history from '{backupPath}'; voting will use an empty history. {exception}");
                    }
                    catch (Exception exception)
                    {
                        Utilities.Logging.log.Error($"Cannot read vote history backup '{backupPath}'. Voting can continue, but history writes are disabled for this session to protect the backup. {exception}");
                        return;
                    }
                }

                if (loaded != null)
                    foreach (var entry in loaded)
                        votedSongs[entry.Key] = entry.Value;

                _voteHistoryLoaded = true;
                if (recover)
                    WriteVotes();
            }
        }

        public static void WriteVotes()
        {
            lock (VoteFileLock)
            {
                if (!_voteHistoryLoaded)
                {
                    Utilities.Logging.log.Warn("Vote history has not been read safely; the existing file will not be overwritten.");
                    return;
                }

                string temporaryPath = null;
                try
                {
                    var json = JsonConvert.SerializeObject(votedSongs);
                    Directory.CreateDirectory(Path.GetDirectoryName(VotedSongsPath));
                    temporaryPath = VotedSongsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                            writer.Write(json);
                        stream.Flush(true);
                    }

                    if (File.Exists(VotedSongsPath))
                    {
                        // Damaged originals must survive later rotation of the last-good backup.
                        var backupPath = _preserveMalformedHistory
                            ? VotedSongsPath + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "-" + Guid.NewGuid().ToString("N") + ".bak"
                            : VotedSongsPath + ".bak";
                        File.Replace(temporaryPath, VotedSongsPath, backupPath);
                        if (_preserveMalformedHistory)
                            Utilities.Logging.log.Warn($"Preserved damaged vote history at '{backupPath}'.");
                    }
                    else
                    {
                        File.Move(temporaryPath, VotedSongsPath);
                    }

                    _preserveMalformedHistory = false;
                }
                catch (Exception exception)
                {
                    Utilities.Logging.log.Error($"Cannot save vote history '{VotedSongsPath}'; the accepted vote remains in memory. {exception}");
                }
                finally
                {
                    if (temporaryPath != null)
                    {
                        try
                        {
                            File.Delete(temporaryPath);
                        }
                        catch (Exception exception)
                        {
                            Utilities.Logging.log.Warn($"Cannot remove temporary vote history '{temporaryPath}'. {exception}");
                        }
                    }
                }
            }
        }

    }
}
