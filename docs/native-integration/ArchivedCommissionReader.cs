using System;

namespace DressmakerSaveRecovery.Integration
{
    public enum CommissionReferenceState
    {
        Resolved,
        Historical,
        NeedsPack,
        InvalidReference
    }

    public sealed class CommissionReference<T> where T : class
    {
        public readonly CommissionReferenceState State;
        public readonly string SavedReference;
        public readonly string SavedOutcome;
        public readonly T Definition;
        public readonly string ArchiveTitle;
        public readonly string ArchiveClient;

        internal CommissionReference(CommissionReferenceState state, string reference, string outcome,
            T definition, string title, string client)
        {
            State = state;
            SavedReference = reference;
            SavedOutcome = outcome;
            Definition = definition;
            ArchiveTitle = title;
            ArchiveClient = client;
        }
    }

    public static class ArchivedCommissionReader
    {
        // Call after content registration, on the raw saved field before typed asset conversion.
        // findRegistered must look up the exact GUID and return null for a missing definition.
        public static CommissionReference<T> Read<T>(string savedReference, bool inCompletedHistory,
            string savedOutcome, string savedTitle, string savedClient, Func<Guid, T> findRegistered) where T : class
        {
            if (findRegistered == null) throw new ArgumentNullException("findRegistered");

            Guid id;
            if (!TryReadId(savedReference, out id))
                return new CommissionReference<T>(CommissionReferenceState.InvalidReference, savedReference,
                    savedOutcome, null, null, null);

            T definition = findRegistered(id);
            if (definition != null)
                return new CommissionReference<T>(CommissionReferenceState.Resolved, savedReference,
                    savedOutcome, definition, null, null);

            bool terminal = savedOutcome == "Failed,1" || savedOutcome == "Succeeded,2" || savedOutcome == "Excelled,3";
            if (!inCompletedHistory || !terminal)
                return new CommissionReference<T>(CommissionReferenceState.NeedsPack, savedReference,
                    savedOutcome, null, null, null);

            // The archive uses the saved dress and outcome. The labels are for display only.
            return new CommissionReference<T>(CommissionReferenceState.Historical, savedReference, savedOutcome, null,
                String.IsNullOrWhiteSpace(savedTitle) ? "Archived commission" : savedTitle,
                String.IsNullOrWhiteSpace(savedClient) ? "Unknown client" : savedClient);
        }

        private static bool TryReadId(string reference, out Guid id)
        {
            id = Guid.Empty;
            if (String.IsNullOrEmpty(reference)) return false;
            int comma = reference.IndexOf(',');
            string key = comma < 0 ? reference : reference.Substring(0, comma);
            if (!Guid.TryParseExact(key, "N", out id) || id == Guid.Empty || key != id.ToString("N")) return false;
            return comma < 0 || !String.IsNullOrWhiteSpace(reference.Substring(comma + 1));
        }
    }
}
