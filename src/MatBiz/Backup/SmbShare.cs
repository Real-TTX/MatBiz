using System.Net;
using System.Net.Sockets;
using MatBiz.Kernel.Texts;
using SMBLibrary;
using SMBLibrary.Client;
using FileAttributes = SMBLibrary.FileAttributes;

namespace MatBiz.Host.Backup;

/// <summary>Where and how to reach a share. The password is in the clear here (the stored one is unprotected by the caller).</summary>
/// <param name="Host">The server (name or address).</param>
/// <param name="Share">The share.</param>
/// <param name="Folder">The folder inside the share (empty: its top).</param>
/// <param name="Domain">The domain of the user, when there is one.</param>
/// <param name="UserName">The user.</param>
/// <param name="Password">The password.</param>
/// <param name="Port">The port; SMBLibrary speaks only to 445.</param>
public sealed record SmbOptions(string Host, string Share, string Folder, string? Domain, string? UserName, string? Password, int Port = SmbShare.SmbPort);

/// <summary>A file in a folder of a share.</summary>
public sealed record RemoteFile(string Name, long Size, DateTime ModifiedUtc);

/// <summary>The answer of a check of a share.</summary>
public sealed record ShareCheck(bool Ok, string Message, long? FreeBytes);

/// <summary>
/// A folder on an SMB share, reached by the program itself over SMB 2/3 (port 445, SMBLibrary; port of generation 2): no mount and no extra rights
/// in the container. A connection is made per operation. A file is written under a name ending in <c>.partial</c> and renamed when it is
/// complete, so a file that is not whole never has its real name. Its messages are texts of the catalogue (<c>backup.Smb.*</c>) in the language
/// of the current flow.
/// </summary>
public sealed class SmbShare(SmbOptions options)
{
    /// <summary>The port of SMB.</summary>
    public const int SmbPort = 445;

    private const int ResponseTimeoutMilliseconds = 60_000;
    private const int MaxChunkBytes = 1024 * 1024;

    public Task<ShareCheck> CheckAsync(CancellationToken ct = default) => Task.Run(
        () =>
        {
            try
            {
                using var session = Connect();
                EnsureFolder(session, string.Empty);

                var probe = Remote(".mb-probe-" + Guid.NewGuid().ToString("N")[..8]);
                CheckStatus(session.Store.CreateFile(out var handle, out _, probe, AccessMask.GENERIC_WRITE | AccessMask.DELETE | AccessMask.SYNCHRONIZE, FileAttributes.Normal, ShareAccess.None, CreateDisposition.FILE_CREATE, CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null), "backup.Smb.Do.Probe");
                try
                {
                    session.Store.WriteFile(out _, handle, 0, "probe"u8.ToArray());
                    session.Store.SetFileInformation(handle, new FileDispositionInformation { DeletePending = true });
                }
                finally
                {
                    session.CloseQuietly(handle);
                }

                return new ShareCheck(true, Text.T("backup.Smb.Connected", options.Host, options.Share, FolderPath()), FreeSpace(session));
            }
            catch (BackupStoreException ex)
            {
                return new ShareCheck(false, ex.Message, null);
            }
        },
        ct);

    /// <summary>The files directly in the configured folder (without the ones still being written).</summary>
    public Task<IReadOnlyList<RemoteFile>> ListAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<RemoteFile>>(
        () =>
        {
            using var session = Connect();
            var opened = session.Store.CreateFile(out var handle, out _, FolderPath(), AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, FileAttributes.Directory, ShareAccess.Read | ShareAccess.Write, CreateDisposition.FILE_OPEN, CreateOptions.FILE_DIRECTORY_FILE, null);
            if (opened is NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND)
            {
                return [];
            }

            CheckStatus(opened, "backup.Smb.Do.OpenFolder");
            try
            {
                var status = session.Store.QueryDirectory(out var entries, handle, "*", FileInformationClass.FileDirectoryInformation);
                if (status is not (NTStatus.STATUS_SUCCESS or NTStatus.STATUS_NO_MORE_FILES))
                {
                    CheckStatus(status, "backup.Smb.Do.List");
                }

                var files = new List<RemoteFile>();
                foreach (var entry in (entries ?? []).OfType<FileDirectoryInformation>())
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.FileName is "." or ".." || entry.FileAttributes.HasFlag(FileAttributes.Directory) || entry.FileName.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    files.Add(new RemoteFile(entry.FileName, entry.EndOfFile, DateTime.SpecifyKind(entry.LastWriteTime, DateTimeKind.Utc)));
                }

                return files;
            }
            finally
            {
                session.CloseQuietly(handle);
            }
        },
        ct);

    /// <summary>Writes a stream as <paramref name="name"/> into the configured folder (which is made when it is missing).</summary>
    public Task WriteAsync(string name, Stream content, CancellationToken ct = default) => Task.Run(
        () =>
        {
            ArgumentNullException.ThrowIfNull(content);
            using var session = Connect();
            EnsureFolder(session, string.Empty);

            var final = Remote(CheckedName(name));
            var partial = final + ".partial";
            CheckStatus(
                session.Store.CreateFile(out var handle, out _, partial, AccessMask.GENERIC_WRITE | AccessMask.DELETE | AccessMask.SYNCHRONIZE, FileAttributes.Normal, ShareAccess.None, CreateDisposition.FILE_OVERWRITE_IF, CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null),
                "backup.Smb.Do.Create");

            var complete = false;
            try
            {
                var chunk = (int)Math.Clamp(session.Client.MaxWriteSize, 4096, MaxChunkBytes);
                var buffer = new byte[chunk];
                long offset = 0;
                int read;
                while ((read = content.Read(buffer, 0, chunk)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    offset = Write(session, handle, offset, buffer, read);
                }

                CheckStatus(session.Store.SetFileInformation(handle, new FileRenameInformationType2 { FileName = final, ReplaceIfExists = true }), "backup.Smb.Do.Rename");
                complete = true;
            }
            finally
            {
                if (!complete)
                {
                    try
                    {
                        session.Store.SetFileInformation(handle, new FileDispositionInformation { DeletePending = true });
                    }
                    catch (Exception)
                    {
                        // the connection is gone with the handle: the share removes what is not closed
                    }
                }

                session.CloseQuietly(handle);
            }
        },
        ct);

    public Task<Stream> OpenReadAsync(string name, CancellationToken ct = default) => Task.Run<Stream>(
        () =>
        {
            var session = Connect();
            try
            {
                var opened = session.Store.CreateFile(out var handle, out _, Remote(CheckedName(name)), AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, FileAttributes.Normal, ShareAccess.Read, CreateDisposition.FILE_OPEN, CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                if (opened is NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND)
                {
                    throw new BackupStoreException(Text.T("backup.Smb.NotThere", name));
                }

                CheckStatus(opened, "backup.Smb.Do.Open");
                session.Store.GetFileInformation(out var info, handle, FileInformationClass.FileStandardInformation);
                var length = info is FileStandardInformation standard ? standard.EndOfFile : 0;
                return new SmbReadStream(session, handle, length, (int)Math.Clamp(session.Client.MaxReadSize, 4096, MaxChunkBytes));
            }
            catch
            {
                session.Dispose();
                throw;
            }
        },
        ct);

    public Task DeleteAsync(string name, CancellationToken ct = default) => Task.Run(
        () =>
        {
            using var session = Connect();
            var status = DeleteExisting(session, Remote(CheckedName(name)));
            if (status is not (NTStatus.STATUS_SUCCESS or NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND))
            {
                CheckStatus(status, "backup.Smb.Do.Delete");
            }
        },
        ct);

    // ------------------------------------------------------------------------------------------ helpers

    private static NTStatus DeleteExisting(Session session, string remote)
    {
        var opened = session.Store.CreateFile(out var handle, out _, remote, AccessMask.DELETE | AccessMask.SYNCHRONIZE, FileAttributes.Normal, ShareAccess.None, CreateDisposition.FILE_OPEN, CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
        if (opened != NTStatus.STATUS_SUCCESS)
        {
            return opened;
        }

        try
        {
            return session.Store.SetFileInformation(handle, new FileDispositionInformation { DeletePending = true });
        }
        finally
        {
            session.CloseQuietly(handle);
        }
    }

    /// <summary>Writes the bytes at the offset; a server may take less than it is given, so it goes on until all is written.</summary>
    private static long Write(Session session, object handle, long offset, byte[] buffer, int count)
    {
        var written = 0;
        while (written < count)
        {
            var slice = new byte[count - written];
            Buffer.BlockCopy(buffer, written, slice, 0, slice.Length);
            CheckStatus(session.Store.WriteFile(out var bytes, handle, offset + written, slice), "backup.Smb.Do.Write");
            if (bytes <= 0)
            {
                throw new BackupStoreException(Text.T("backup.Smb.TakesNothing"));
            }

            written += bytes;
        }

        return offset + count;
    }

    private sealed class SmbReadStream(Session session, object handle, long length, int chunk) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = length - _position;
            if (remaining <= 0 || count == 0)
            {
                return 0;
            }

            var wanted = (int)Math.Min(Math.Min(count, chunk), remaining);
            var status = session.Store.ReadFile(out var data, handle, _position, wanted);
            if (status == NTStatus.STATUS_END_OF_FILE || data is null || data.Length == 0)
            {
                return 0;
            }

            CheckStatus(status, "backup.Smb.Do.Read");
            Buffer.BlockCopy(data, 0, buffer, offset, data.Length);
            _position += data.Length;
            return data.Length;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                session.CloseQuietly(handle);
                session.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>A plain file name: no folder, no "." or "..".</summary>
    private static string CheckedName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(['/', '\\', ':']) < 0 && name is not ("." or "..")
            ? name
            : throw new BackupStoreException(Text.T("backup.Smb.BadPath"));

    private string FolderPath()
    {
        var parts = (options.Folder ?? string.Empty).Split('/', '\\').Where(s => s.Length > 0).ToList();
        return parts.Any(p => p is "." or "..") ? throw new BackupStoreException(Text.T("backup.Smb.BadPath")) : string.Join('\\', parts);
    }

    private string Remote(string name)
    {
        var folder = FolderPath();
        return folder.Length == 0 ? name : folder + "\\" + name;
    }

    private void EnsureFolder(Session session, string subFolder)
    {
        var current = string.Empty;
        var all = string.Join('\\', new[] { FolderPath(), subFolder }.Where(s => s.Length > 0));
        foreach (var segment in all.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Length == 0 ? segment : current + "\\" + segment;
            if (Exists(session, current))
            {
                continue;
            }

            CheckStatus(session.Store.CreateFile(out var handle, out _, current, AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE, FileAttributes.Directory, ShareAccess.None, CreateDisposition.FILE_CREATE, CreateOptions.FILE_DIRECTORY_FILE, null), "backup.Smb.Do.MakeFolder");
            session.CloseQuietly(handle);
        }
    }

    private static bool Exists(Session session, string remote)
    {
        var status = session.Store.CreateFile(out var handle, out _, remote, AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, FileAttributes.Normal, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateDisposition.FILE_OPEN, CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
        if (status != NTStatus.STATUS_SUCCESS)
        {
            return false;
        }

        session.CloseQuietly(handle);
        return true;
    }

    private static long? FreeSpace(Session session)
    {
        var status = session.Store.GetFileSystemInformation(out var info, FileSystemInformationClass.FileFsFullSizeInformation);
        if (status != NTStatus.STATUS_SUCCESS || info is not FileFsFullSizeInformation size)
        {
            return null;
        }

        return size.CallerAvailableAllocationUnits * size.SectorsPerAllocationUnit * size.BytesPerSector;
    }

    // ------------------------------------------------------------------------------------------ connection

    private sealed class Session(SMB2Client client, ISMBFileStore store) : IDisposable
    {
        public SMB2Client Client { get; } = client;

        public ISMBFileStore Store { get; } = store;

        public void CloseQuietly(object handle)
        {
            try
            {
                Store.CloseFile(handle);
            }
            catch (Exception)
            {
                // the connection is gone, so is the handle
            }
        }

        public void Dispose()
        {
            try
            {
                Store.Disconnect();
            }
            catch (Exception)
            {
                // the connection is at its end anyway
            }

            Close(Client);
        }
    }

    private Session Connect()
    {
        if (string.IsNullOrWhiteSpace(options.Share))
        {
            throw new BackupStoreException(Text.T("backup.Smb.NoShare"));
        }

        var client = Login(options);
        var store = client.TreeConnect(options.Share, out var status);
        if (status != NTStatus.STATUS_SUCCESS || store is null)
        {
            Close(client);
            throw new BackupStoreException(status == NTStatus.STATUS_BAD_NETWORK_NAME
                ? Text.T("backup.Smb.ShareNotFound", options.Share, options.Host)
                : Text.T("backup.Smb.ShareFailed", options.Share, options.Host, Describe(status)));
        }

        return new Session(client, store);
    }

    private static SMB2Client Login(SmbOptions target)
    {
        if (string.IsNullOrWhiteSpace(target.Host))
        {
            throw new BackupStoreException(Text.T("backup.Smb.NoServer"));
        }

        if (target.Port != SmbPort)
        {
            throw new BackupStoreException(Text.T("backup.Smb.OnlyPort", target.Port));
        }

        IPAddress address;
        try
        {
            address = IPAddress.TryParse(target.Host, out var parsed)
                ? parsed
                : Dns.GetHostAddresses(target.Host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                  ?? throw new BackupStoreException(Text.T("backup.Smb.UnknownServer", target.Host));
        }
        catch (SocketException ex)
        {
            throw new BackupStoreException(Text.T("backup.Smb.UnknownServer", target.Host), ex);
        }

        var client = new SMB2Client(ResponseTimeoutMilliseconds);
        bool connected;
        try
        {
            connected = client.Connect(address, SMBTransportType.DirectTCPTransport);
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
        {
            throw new BackupStoreException(Text.T("backup.Smb.NoConnection", target.Host), ex);
        }

        if (!connected)
        {
            throw new BackupStoreException(PortIsOpen(address) ? Text.T("backup.Smb.NoDialect", target.Host) : Text.T("backup.Smb.NoConnection", target.Host));
        }

        var login = client.Login(target.Domain ?? string.Empty, target.UserName ?? string.Empty, target.Password ?? string.Empty);
        if (login != NTStatus.STATUS_SUCCESS)
        {
            client.Disconnect();
            throw new BackupStoreException(login is NTStatus.STATUS_LOGON_FAILURE or NTStatus.STATUS_WRONG_PASSWORD
                ? Text.T("backup.Smb.WrongPassword", target.Host)
                : Text.T("backup.Smb.LoginFailed", target.Host, Describe(login)));
        }

        return client;
    }

    private static bool PortIsOpen(IPAddress address)
    {
        try
        {
            using var probe = new TcpClient(address.AddressFamily);
            return probe.ConnectAsync(address, SmbPort).Wait(TimeSpan.FromSeconds(3)) && probe.Connected;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void Close(SMB2Client client)
    {
        try
        {
            client.Logoff();
        }
        catch (Exception)
        {
            // the connection is at its end anyway
        }

        try
        {
            client.Disconnect();
        }
        catch (Exception)
        {
            // dito
        }
    }

    private static void CheckStatus(NTStatus status, string doingKey)
    {
        if (status is NTStatus.STATUS_SUCCESS or NTStatus.STATUS_END_OF_FILE)
        {
            return;
        }

        throw new BackupStoreException(Text.T("backup.Smb.Failed", Text.T(doingKey), Describe(status)));
    }

    private static string Describe(NTStatus status) => status switch
    {
        NTStatus.STATUS_LOGON_FAILURE or NTStatus.STATUS_WRONG_PASSWORD => Text.T("backup.Smb.Status.WrongPassword"),
        NTStatus.STATUS_ACCOUNT_DISABLED => Text.T("backup.Smb.Status.Disabled"),
        NTStatus.STATUS_ACCOUNT_LOCKED_OUT => Text.T("backup.Smb.Status.Locked"),
        NTStatus.STATUS_PASSWORD_EXPIRED => Text.T("backup.Smb.Status.Expired"),
        NTStatus.STATUS_ACCESS_DENIED => Text.T("backup.Smb.Status.Denied"),
        NTStatus.STATUS_BAD_NETWORK_NAME => Text.T("backup.Smb.Status.NoShare"),
        NTStatus.STATUS_OBJECT_NAME_NOT_FOUND or NTStatus.STATUS_OBJECT_PATH_NOT_FOUND or NTStatus.STATUS_NO_SUCH_FILE => Text.T("backup.Smb.Status.NotFound"),
        NTStatus.STATUS_OBJECT_NAME_COLLISION => Text.T("backup.Smb.Status.Exists"),
        NTStatus.STATUS_DISK_FULL => Text.T("backup.Smb.Status.Full"),
        NTStatus.STATUS_SHARING_VIOLATION => Text.T("backup.Smb.Status.InUse"),
        NTStatus.STATUS_NOT_SUPPORTED => Text.T("backup.Smb.Status.NotSupported"),
        _ => status.ToString(),
    };
}
