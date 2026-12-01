namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private enum DestinationReservation { Granted, Conflict }
        private int reservedCandidates;
        private bool DestinationAvailable(string target) => destinationClaims.Available(carrierName, target);
    }
}
