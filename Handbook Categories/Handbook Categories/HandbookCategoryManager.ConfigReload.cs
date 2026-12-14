using System;
using System.IO;
using Newtonsoft.Json;
using Vintagestory.API.Config;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Picks up hand edits to the two config files without a restart. When the handbook opens we
    /// compare the files' last-write times with the last time we read or wrote them; if either was
    /// changed outside the game, it's checked for JSON mistakes and then reloaded.
    /// </summary>
    internal static partial class HandbookCategoryManager
    {
        private static DateTime lastKnownMainConfigWriteUtc;
        private static DateTime lastKnownGroupConfigWriteUtc;
        private static bool configWriteTimesKnown;

        /// <summary>Call after this mod reads or writes either config file, so its own saves don't count as edits.</summary>
        internal static void RememberConfigFileTimes()
        {
            lastKnownMainConfigWriteUtc = GetConfigFileWriteTimeUtc(HandbookCategoriesConfig.ConfigFileName);
            lastKnownGroupConfigWriteUtc = GetConfigFileWriteTimeUtc(HandbookGroupConfig.ConfigFileName);
            configWriteTimesKnown = capi != null;
        }

        /// <summary>Reloads the config if either file was edited since we last touched it. Returns true when it reloaded.</summary>
        internal static bool ReloadIfConfigFilesEdited()
        {
            if (capi == null || !configWriteTimesKnown)
            {
                return false;
            }

            DateTime mainWrite = GetConfigFileWriteTimeUtc(HandbookCategoriesConfig.ConfigFileName);
            DateTime groupWrite = GetConfigFileWriteTimeUtc(HandbookGroupConfig.ConfigFileName);
            if (mainWrite == lastKnownMainConfigWriteUtc && groupWrite == lastKnownGroupConfigWriteUtc)
            {
                return false;
            }

            // Remember these times now, so a file with a mistake in it is reported once rather than on every open.
            lastKnownMainConfigWriteUtc = mainWrite;
            lastKnownGroupConfigWriteUtc = groupWrite;

            bool mainOk = IsConfigFileUsable<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName);
            bool groupsOk = IsConfigFileUsable<HandbookGroupConfig>(HandbookGroupConfig.ConfigFileName);
            if (!mainOk || !groupsOk)
            {
                return false;
            }

            capi.Logger?.Notification("[Enhanced Handbook] Config files were edited; reloading them.");
            ReloadConfiguration();
            capi.ShowChatMessage("[Enhanced Handbook] Loaded your changes to the config files.");
            return true;
        }

        private static bool IsConfigFileUsable<T>(string fileName)
        {
            string path = GetConfigFilePath(fileName);
            if (path == null || !File.Exists(path))
            {
                return true;
            }

            try
            {
                JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
                return true;
            }
            catch (JsonException ex)
            {
                int line = ex is JsonReaderException readerEx ? readerEx.LineNumber
                    : ex is JsonSerializationException serializationEx ? serializationEx.LineNumber
                    : 0;

                string backup = BackUpConfigFile(fileName, "broken");
                string where = line > 0 ? $" around line {line}" : string.Empty;
                string copy = backup != null
                    ? $" A copy of your file was saved as {backup}, in case the game saves over it."
                    : string.Empty;

                capi.Logger?.Warning("[Enhanced Handbook] Couldn't read {0}: {1}", fileName, ex.Message);
                capi.ShowChatMessage($"[Enhanced Handbook] {fileName} has a mistake{where}, so your changes weren't loaded. Fix it, save, and reopen the handbook.{copy}");
                return false;
            }
            catch (Exception ex)
            {
                capi.Logger?.Warning("[Enhanced Handbook] Couldn't read {0}: {1}", fileName, ex.Message);
                return false;
            }
        }

        private static string GetConfigFilePath(string fileName)
        {
            try
            {
                string folder = GamePaths.ModConfig;
                return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, fileName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static DateTime GetConfigFileWriteTimeUtc(string fileName)
        {
            try
            {
                string path = GetConfigFilePath(fileName);
                return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (Exception)
            {
                return DateTime.MinValue;
            }
        }

        /// <summary>Copies a config file next to itself as "Name.tag.json". Returns the copy's file name, or null.</summary>
        private static string BackUpConfigFile(string fileName, string tag)
        {
            try
            {
                string path = GetConfigFilePath(fileName);
                if (path == null || !File.Exists(path))
                {
                    return null;
                }

                string backupName = string.Concat(Path.GetFileNameWithoutExtension(fileName), ".", tag, Path.GetExtension(fileName));
                File.Copy(path, Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, backupName), overwrite: true);
                return backupName;
            }
            catch (Exception ex)
            {
                capi?.Logger?.Warning("[Enhanced Handbook] Couldn't back up {0}: {1}", fileName, ex.Message);
                return null;
            }
        }
    }
}
