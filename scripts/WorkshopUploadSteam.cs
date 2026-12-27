using System;
using Steamworks;

internal sealed class WorkshopUploadSteam : IDisposable
{
    private CallResult<CreateItemResult_t> _create;
    private CallResult<SubmitItemUpdateResult_t> _submit;
    private UGCUpdateHandle_t _update;
    public bool Online => SteamManager.Initialized && SteamUser.BLoggedOn();

    public bool Create(Action<WorkshopReply> callback)
    {
        _create = CallResult<CreateItemResult_t>.Create((r, io) => callback(new(r.m_eResult, io,
            r.m_nPublishedFileId.m_PublishedFileId, r.m_bUserNeedsToAcceptWorkshopLegalAgreement)));
        var call = SteamUGC.CreateItem(SteamUtils.GetAppID(), EWorkshopFileType.k_EWorkshopFileTypeCommunity);
        if (call == SteamAPICall_t.Invalid) return false;
        _create.Set(call);
        return true;
    }

    public void Submit(WorkshopContent content, ulong id, WorkshopVisibility? visibility, Action<WorkshopReply> callback)
    {
        _update = SteamUGC.StartItemUpdate(SteamUtils.GetAppID(), new PublishedFileId_t(id));
        Require(_update != UGCUpdateHandle_t.Invalid, nameof(SteamUGC.StartItemUpdate));
        Require(SteamUGC.SetItemTitle(_update, content.Title), nameof(SteamUGC.SetItemTitle));
        Require(SteamUGC.SetItemDescription(_update, content.Description), nameof(SteamUGC.SetItemDescription));
        Require(SteamUGC.SetItemContent(_update, content.Folder), nameof(SteamUGC.SetItemContent));
        if (content.Preview != null) Require(SteamUGC.SetItemPreview(_update, content.Preview), nameof(SteamUGC.SetItemPreview));
        if (visibility is WorkshopVisibility selected)
        {
            var steamVisibility = selected switch
            {
                WorkshopVisibility.Private => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate,
                WorkshopVisibility.FriendsOnly => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly,
                WorkshopVisibility.Public => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic,
                _ => throw new ArgumentOutOfRangeException(nameof(visibility)),
            };
            Require(SteamUGC.SetItemVisibility(_update, steamVisibility), nameof(SteamUGC.SetItemVisibility));
        }
        _submit = CallResult<SubmitItemUpdateResult_t>.Create((r, io) => callback(new(r.m_eResult, io,
            r.m_nPublishedFileId.m_PublishedFileId, r.m_bUserNeedsToAcceptWorkshopLegalAgreement)));
        var call = SteamUGC.SubmitItemUpdate(_update, "");
        Require(call != SteamAPICall_t.Invalid, nameof(SteamUGC.SubmitItemUpdate));
        _submit.Set(call);
    }

    private static void Require(bool accepted, string operation)
    {
        if (!accepted) throw new InvalidOperationException(Loc.TrF("upload.rejected", operation));
    }

    public (int, ulong, ulong) Progress()
    {
        var stage = SteamUGC.GetItemUpdateProgress(_update, out ulong done, out ulong total);
        return ((int)stage, done, total);
    }

    public void Dispose()
    {
        _create?.Dispose();
        _submit?.Dispose();
        _create = null;
        _submit = null;
    }
}
