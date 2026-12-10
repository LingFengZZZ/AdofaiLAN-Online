namespace AdofaiLANOnline
{
    internal sealed partial class LanServer
    {
        /// <summary>
        /// Updates the room metadata the host may change after creation. The chart package, its
        /// hash, the chart title/artist read from it and the listening port stay fixed: changing
        /// them would invalidate every client.
        /// </summary>
        internal bool UpdateSettings(string name, string description, string password, int capacity, bool syncMode)
        {
            lock (_gate)
            {
                // A capacity below the current head count would make the room look invalid.
                if (_stopped || capacity < 2 || capacity > MaxCapacity || capacity < _members.Count + 1) return false;
                _name = name;
                _description = description;
                // null means "keep the current password", so an untouched field cannot publish a room.
                if (password != null) _password = password;
                _capacity = capacity;
                _syncMode = syncMode;
                Publish();
                return true;
            }
        }
    }
}
