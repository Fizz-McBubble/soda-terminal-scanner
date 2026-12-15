using ZZZScannerNext.Cleaning;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    private const int PanelChangeTolerance = 8;
    private const int PanelStrongChangeTolerance = PanelChangeTolerance * 2;
    private const int PanelStableTolerance = 4;
    private const double MinReliablePanelChangeMs = 25.0;
    private const int ListMovementTolerance = 6;
    private const int ListStableTolerance = 4;
    private const int ScrollMaxSmallTicks = 6;
    private const int VerifiedScrollTransactionLimit = 2;
    private const int VerifiedScrollDetentBurstCount = 1;
    private const int VerifiedScrollDetentBurstIntervalMs = 20;
    private const int VerifiedScrollHoverSettleMilliseconds = 40;
    private const int VerifiedScrollReleaseSamples = 6;
    private const int VerifiedScrollReleaseStableFrames = 2;
    private const int SignatureColumns = 8;
    private const int SignatureRows = 4;

    private readonly ScanProfileFile _profiles;
    private readonly WikiData _wikiData;

    public ScanController(ScanProfileFile profiles, WikiData wikiData)
    {
        _profiles = profiles;
        _wikiData = wikiData;
    }
}
