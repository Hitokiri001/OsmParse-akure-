using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OsmSharp;
using OsmSharp.Streams;
using UnityEngine;

/// <summary>
/// Loads individual .pbf tile files by chunk coordinate.
/// Uses OsmSharp's PBFOsmStreamSource — requires protobuf-net v2.4.6 in Plugins.
/// Tiles are named tile_X_Y.pbf and located in a configurable folder.
///
/// Reads go through StreamingAssetsReader rather than System.IO.File
/// directly — on Android, StreamingAssets lives inside the compressed APK
/// (a jar:file://...!/assets/... path), which System.IO cannot read at all.
/// This worked in the Editor (StreamingAssets is a real folder there) and
/// silently produced zero tiles on-device — see StreamingAssetsReader.cs.
/// </summary>
public class OsmLoader
{
    public string TilesFolder { get; private set; }

    public OsmLoader(string tilesFolder)
    {
        TilesFolder = tilesFolder;
    }

    /// <summary>
    /// Loads the .pbf tile for a given chunk coordinate asynchronously.
    /// Returns an empty list if the tile file does not exist or fails to
    /// read/parse. Safe to call from a background thread — the actual file
    /// read hops onto the main thread internally (see StreamingAssetsReader);
    /// parsing then runs on a background thread as before.
    /// </summary>
    public async Task<List<OsmGeo>> LoadTileAsync(
        Vector2Int chunkCoord,
        CancellationToken cancellationToken = default)
    {
        string path = GetTilePath(chunkCoord);

        byte[] bytes;
        try
        {
            bytes = await StreamingAssetsReader.ReadBytesAsync(path);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[OsmLoader] Failed to read tile {chunkCoord}: {e.Message}");
            return new List<OsmGeo>();
        }

        if (bytes == null || bytes.Length == 0)
            return new List<OsmGeo>();

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            // Parsing is pure CPU work on an in-memory buffer (no file
            // handle involved anymore), so it's still safe and worthwhile
            // to run on a background thread — only the read itself needed
            // the main-thread UnityWebRequest hop.
            return await Task.Run(() => ParsePBF(bytes, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return new List<OsmGeo>();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[OsmLoader] Failed to parse tile {chunkCoord}: {e.Message}");
            return new List<OsmGeo>();
        }
    }

    /// <summary>
    /// Returns true if a tile file exists for the given chunk coordinate.
    /// This now requires an actual async read attempt — System.IO.File.Exists
    /// cannot see inside the APK on Android, so there's no cheap synchronous
    /// existence check anymore. Prefer calling LoadTileAsync directly where
    /// possible (it already treats "missing" and "empty" identically) rather
    /// than checking existence first and then loading separately.
    /// </summary>
    public async Task<bool> TileExistsAsync(Vector2Int chunkCoord)
    {
        byte[] bytes = await StreamingAssetsReader.ReadBytesAsync(GetTilePath(chunkCoord));
        return bytes != null && bytes.Length > 0;
    }

    /// <summary>
    /// Returns the full file path for a tile at the given chunk coordinate.
    /// </summary>
    public string GetTilePath(Vector2Int chunkCoord)
    {
        return Path.Combine(TilesFolder, $"tile_{chunkCoord.x}_{chunkCoord.y}.pbf");
    }

    // --- Private ---

    private static List<OsmGeo> ParsePBF(byte[] bytes, CancellationToken token)
    {
        var results = new List<OsmGeo>();

        using (var stream = new MemoryStream(bytes))
        {
            var source = new PBFOsmStreamSource(stream);
            foreach (OsmGeo element in source)
            {
                token.ThrowIfCancellationRequested();
                results.Add(element);
            }
        }

        return results;
    }
}
