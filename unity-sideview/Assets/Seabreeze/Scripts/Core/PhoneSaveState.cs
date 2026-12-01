using System;
using System.Collections.Generic;

namespace Seabreeze
{
    // Player-owned preferences and witnessed experiences only. Never a copy of NPC memory.
    [Serializable]
    public sealed class PhoneSaveState
    {
        public string worldId = "";
        public string pinnedTaskId = "";
        public List<string> readMessageIds = new List<string>();
        public List<string> favoriteMemoryIds = new List<string>();
        public List<PhoneMetPerson> metPeople = new List<PhoneMetPerson>();
        public List<PhoneSavedMemory> memories = new List<PhoneSavedMemory>();
        // A save-owned album survives loading and never mixes photographs from a new game.
        public string albumId = "";
        public List<PhoneSavedPhoto> photos = new List<PhoneSavedPhoto>();
        // Eavesdropped adjacent-room A2A transcripts witnessed through walls.
        public List<PhoneSavedRecording> recordings = new List<PhoneSavedRecording>();
        // Accepted private exchanges only. Pending / failed requests are never history.
        public List<PhoneChatExchange> chatExchanges = new List<PhoneChatExchange>();

        public void Sanitize()
        {
            if (worldId == null) worldId = "";
            if (pinnedTaskId == null) pinnedTaskId = "";
            if (readMessageIds == null) readMessageIds = new List<string>();
            if (favoriteMemoryIds == null) favoriteMemoryIds = new List<string>();
            if (metPeople == null) metPeople = new List<PhoneMetPerson>();
            if (memories == null) memories = new List<PhoneSavedMemory>();
            if (albumId == null) albumId = "";
            if (photos == null) photos = new List<PhoneSavedPhoto>();
            if (recordings == null) recordings = new List<PhoneSavedRecording>();
            if (chatExchanges == null) chatExchanges = new List<PhoneChatExchange>();
            readMessageIds.RemoveAll(string.IsNullOrEmpty);
            favoriteMemoryIds.RemoveAll(string.IsNullOrEmpty);
            metPeople.RemoveAll(p => p == null || string.IsNullOrEmpty(p.actorId));
            memories.RemoveAll(m => m == null || string.IsNullOrEmpty(m.id));
            photos.RemoveAll(p => p == null || string.IsNullOrEmpty(p.id));
            recordings.RemoveAll(r => r == null || string.IsNullOrEmpty(r.id));
            chatExchanges.RemoveAll(e => e == null || string.IsNullOrEmpty(e.requestId)
                || string.IsNullOrEmpty(e.actorId) || string.IsNullOrWhiteSpace(e.reply));
            foreach (var memory in memories)
                if (memory.actorIds == null) memory.actorIds = Array.Empty<string>();
            foreach (var photo in photos)
            {
                if (photo.capturedActorIds == null) photo.capturedActorIds = Array.Empty<string>();
                if (photo.presentedToActors == null) photo.presentedToActors = Array.Empty<string>();
            }
            foreach (var rec in recordings)
            {
                if (rec.actorIds == null) rec.actorIds = Array.Empty<string>();
                if (rec.presentedToActors == null) rec.presentedToActors = Array.Empty<string>();
            }
        }
    }

    [Serializable]
    public sealed class PhoneChatExchange
    {
        public string requestId, threadId, actorId, message, reply, receivedUtc;
        public int day, period;
    }

    [Serializable]
    public sealed class PhoneSavedPhoto
    {
        // Relative basenames only. Absolute OS paths are never serialized into a save.
        public string id, fileName, thumbnailFileName, title, place, capturedUtc;
        public int day, period, width, height;
        // Pillar 2 physical evidence fields (optional; empty for ordinary scenery photos)
        public bool isEvidence;
        public string evidenceId, evidenceTitle, evidenceSummary, spotId;
        public string[] capturedActorIds = Array.Empty<string>();
        public string[] presentedToActors = Array.Empty<string>();
    }

    [Serializable]
    public sealed class PhoneSavedRecording
    {
        public string id, title, place, roomPlace, summary, transcript, capturedUtc;
        public int day, period;
        public string[] actorIds = Array.Empty<string>();
        public string[] presentedToActors = Array.Empty<string>();
    }

    [Serializable]
    public sealed class PhoneMetPerson
    {
        public string actorId, source, place;
        public int day, period;
    }

    [Serializable]
    public sealed class PhoneSavedMemory
    {
        public string id, title, text, place, sourceId;
        public int day, period;
        public string[] actorIds = Array.Empty<string>();
    }
}
