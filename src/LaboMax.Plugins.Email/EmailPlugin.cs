using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using MimeKit;
using System.Runtime.Versioning;

namespace LaboMax.Plugins.Email;

/// <summary>
/// Email 플러그인 - SMTP/IMAP 지원.
/// OpenClaw 스타일의 이메일 자동화 기능 제공.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.email",
    Name = "Email Plugin",
    Description = "SMTP로 이메일 전송, IMAP으로 이메일 수신 및 관리",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class EmailPlugin : PluginBase
{
    private readonly ILogger<EmailPlugin> _logger;

    public EmailPlugin(ILogger<EmailPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("Email plugin initialized - SMTP/IMAP ready");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region SMTP Actions

    /// <summary>
    /// 이메일을 전송합니다.
    /// </summary>
    [Action(
        Name = "SendEmail",
        Description = "SMTP를 통해 이메일을 전송합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<EmailSendResult>> SendEmailAsync(
        [ActionParam(Description = "SMTP 서버 주소", Required = true)] string smtpServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호 또는 앱 비밀번호", Required = true)] string password,
        [ActionParam(Description = "받는 사람 이메일", Required = true)] string to,
        [ActionParam(Description = "제목", Required = true)] string subject,
        [ActionParam(Description = "본문 내용", Required = true)] string body,
        [ActionParam(Description = "SMTP 포트 (기본: 587)")] int port = 587,
        [ActionParam(Description = "보내는 사람 이름")] string? fromName = null,
        [ActionParam(Description = "HTML 형식 여부")] bool isHtml = false,
        [ActionParam(Description = "참조(CC)")] string? cc = null,
        [ActionParam(Description = "숨은참조(BCC)")] string? bcc = null,
        [ActionParam(Description = "첨부파일 경로 (쉼표 구분)")] string? attachments = null,
        [ActionParam(Description = "SSL/TLS 사용")] bool useSsl = true,
        CancellationToken ct = default)
    {
        try
        {
            _logger.LogInformation("Sending email to {To} via {Server}", to, smtpServer);

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(fromName ?? username, username));

            // 받는 사람 추가 (쉼표 구분 가능)
            foreach (var recipient in to.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                message.To.Add(MailboxAddress.Parse(recipient.Trim()));
            }

            // CC 추가
            if (!string.IsNullOrEmpty(cc))
            {
                foreach (var recipient in cc.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    message.Cc.Add(MailboxAddress.Parse(recipient.Trim()));
                }
            }

            // BCC 추가
            if (!string.IsNullOrEmpty(bcc))
            {
                foreach (var recipient in bcc.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    message.Bcc.Add(MailboxAddress.Parse(recipient.Trim()));
                }
            }

            message.Subject = subject;

            // 본문 및 첨부파일 구성
            var builder = new BodyBuilder();
            if (isHtml)
                builder.HtmlBody = body;
            else
                builder.TextBody = body;

            // 첨부파일 추가
            if (!string.IsNullOrEmpty(attachments))
            {
                foreach (var path in attachments.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmedPath = path.Trim();
                    if (File.Exists(trimmedPath))
                    {
                        await builder.Attachments.AddAsync(trimmedPath, ct);
                        _logger.LogDebug("Added attachment: {Path}", trimmedPath);
                    }
                    else
                    {
                        _logger.LogWarning("Attachment not found: {Path}", trimmedPath);
                    }
                }
            }

            message.Body = builder.ToMessageBody();

            using var client = new SmtpClient();
            await client.ConnectAsync(smtpServer, port, useSsl, ct);
            await client.AuthenticateAsync(username, password, ct);
            var response = await client.SendAsync(message, ct);
            await client.DisconnectAsync(true, ct);

            _logger.LogInformation("Email sent successfully to {To}", to);

            return Result<EmailSendResult>.Success(new EmailSendResult(
                Success: true,
                MessageId: message.MessageId,
                Response: response
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email to {To}", to);
            return Error.External($"Failed to send email: {ex.Message}");
        }
    }

    /// <summary>
    /// 템플릿 기반 이메일을 전송합니다.
    /// </summary>
    [Action(
        Name = "SendTemplateEmail",
        Description = "템플릿을 사용하여 이메일을 전송합니다. {{변수}} 형식으로 치환",
        Risk = RiskLevel.Medium)]
    public async Task<Result<EmailSendResult>> SendTemplateEmailAsync(
        [ActionParam(Description = "SMTP 서버", Required = true)] string smtpServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "받는 사람", Required = true)] string to,
        [ActionParam(Description = "제목 템플릿", Required = true)] string subjectTemplate,
        [ActionParam(Description = "본문 템플릿", Required = true)] string bodyTemplate,
        [ActionParam(Description = "변수 (JSON 형식: {\"name\":\"value\"})", Required = true)] string variables,
        [ActionParam(Description = "포트")] int port = 587,
        [ActionParam(Description = "HTML 형식")] bool isHtml = true,
        CancellationToken ct = default)
    {
        try
        {
            var varsDict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(variables);
            if (varsDict == null)
                return Error.Validation("Invalid variables JSON");

            var subject = ReplaceTemplateVariables(subjectTemplate, varsDict);
            var body = ReplaceTemplateVariables(bodyTemplate, varsDict);

            return await SendEmailAsync(smtpServer, username, password, to, subject, body, port, null, isHtml, ct: ct);
        }
        catch (System.Text.Json.JsonException ex)
        {
            return Error.Validation($"Invalid variables JSON: {ex.Message}");
        }
    }

    #endregion

    #region IMAP Actions

    /// <summary>
    /// 이메일을 가져옵니다.
    /// </summary>
    [Action(
        Name = "FetchEmails",
        Description = "IMAP을 통해 이메일을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<EmailFetchResult>> FetchEmailsAsync(
        [ActionParam(Description = "IMAP 서버", Required = true)] string imapServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "포트")] int port = 993,
        [ActionParam(Description = "폴더")] string folder = "INBOX",
        [ActionParam(Description = "최대 개수")] int maxCount = 10,
        [ActionParam(Description = "읽지 않은 메일만")] bool unreadOnly = false,
        [ActionParam(Description = "검색 필터 (발신자)")] string? fromFilter = null,
        [ActionParam(Description = "검색 필터 (제목 포함)")] string? subjectFilter = null,
        [ActionParam(Description = "이후 날짜 (yyyy-MM-dd)")] string? sinceDate = null,
        CancellationToken ct = default)
    {
        try
        {
            _logger.LogInformation("Fetching emails from {Server}/{Folder}", imapServer, folder);

            using var client = new ImapClient();
            await client.ConnectAsync(imapServer, port, true, ct);
            await client.AuthenticateAsync(username, password, ct);

            var mailFolder = await client.GetFolderAsync(folder, ct);
            await mailFolder.OpenAsync(FolderAccess.ReadOnly, ct);

            // 검색 쿼리 구성
            var query = BuildSearchQuery(unreadOnly, fromFilter, subjectFilter, sinceDate);
            var uids = await mailFolder.SearchAsync(query, ct);

            var emails = new List<EmailMessage>();
            var count = 0;

            foreach (var uid in uids.Reverse()) // 최신순
            {
                if (count >= maxCount) break;

                var message = await mailFolder.GetMessageAsync(uid, ct);
                emails.Add(new EmailMessage(
                    Uid: uid.Id,
                    From: message.From.ToString(),
                    To: message.To.ToString(),
                    Subject: message.Subject ?? "(No Subject)",
                    Date: message.Date.DateTime,
                    Body: message.TextBody ?? message.HtmlBody ?? "",
                    IsHtml: message.HtmlBody != null,
                    HasAttachments: message.Attachments.Any()
                ));
                count++;
            }

            await client.DisconnectAsync(true, ct);

            _logger.LogInformation("Fetched {Count} emails", emails.Count);

            return Result<EmailFetchResult>.Success(new EmailFetchResult(
                Emails: emails,
                TotalCount: uids.Count,
                FetchedCount: emails.Count
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch emails");
            return Error.External($"Failed to fetch emails: {ex.Message}");
        }
    }

    /// <summary>
    /// 특정 이메일의 상세 정보를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetEmailDetail",
        Description = "특정 이메일의 상세 정보와 첨부파일 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<EmailDetailResult>> GetEmailDetailAsync(
        [ActionParam(Description = "IMAP 서버", Required = true)] string imapServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "이메일 UID", Required = true)] uint emailUid,
        [ActionParam(Description = "포트")] int port = 993,
        [ActionParam(Description = "폴더")] string folder = "INBOX",
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await client.ConnectAsync(imapServer, port, true, ct);
            await client.AuthenticateAsync(username, password, ct);

            var mailFolder = await client.GetFolderAsync(folder, ct);
            await mailFolder.OpenAsync(FolderAccess.ReadOnly, ct);

            var message = await mailFolder.GetMessageAsync(new UniqueId(emailUid), ct);

            var attachments = message.Attachments.Select(a => new AttachmentInfo(
                FileName: a.ContentDisposition?.FileName ?? "unknown",
                ContentType: a.ContentType.MimeType,
                Size: (a as MimePart)?.Content?.Stream?.Length ?? 0
            )).ToList();

            await client.DisconnectAsync(true, ct);

            return Result<EmailDetailResult>.Success(new EmailDetailResult(
                Uid: emailUid,
                From: message.From.ToString(),
                To: message.To.ToString(),
                Cc: message.Cc.ToString(),
                Subject: message.Subject ?? "",
                Date: message.Date.DateTime,
                TextBody: message.TextBody,
                HtmlBody: message.HtmlBody,
                Attachments: attachments
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get email detail");
            return Error.External($"Failed to get email detail: {ex.Message}");
        }
    }

    /// <summary>
    /// 이메일 첨부파일을 다운로드합니다.
    /// </summary>
    [Action(
        Name = "DownloadAttachment",
        Description = "이메일 첨부파일을 지정된 경로에 다운로드합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string[]>> DownloadAttachmentAsync(
        [ActionParam(Description = "IMAP 서버", Required = true)] string imapServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "이메일 UID", Required = true)] uint emailUid,
        [ActionParam(Description = "저장 폴더", Required = true)] string savePath,
        [ActionParam(Description = "포트")] int port = 993,
        [ActionParam(Description = "폴더")] string folder = "INBOX",
        CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(savePath);

            using var client = new ImapClient();
            await client.ConnectAsync(imapServer, port, true, ct);
            await client.AuthenticateAsync(username, password, ct);

            var mailFolder = await client.GetFolderAsync(folder, ct);
            await mailFolder.OpenAsync(FolderAccess.ReadOnly, ct);

            var message = await mailFolder.GetMessageAsync(new UniqueId(emailUid), ct);

            var savedFiles = new List<string>();
            foreach (var attachment in message.Attachments)
            {
                var fileName = attachment.ContentDisposition?.FileName ?? $"attachment_{Guid.NewGuid()}";
                var filePath = Path.Combine(savePath, fileName);

                if (attachment is MimePart part)
                {
                    using var stream = File.Create(filePath);
                    await part.Content.DecodeToAsync(stream, ct);
                    savedFiles.Add(filePath);
                    _logger.LogInformation("Saved attachment: {Path}", filePath);
                }
            }

            await client.DisconnectAsync(true, ct);

            return Result<string[]>.Success(savedFiles.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to download attachment");
            return Error.External($"Failed to download attachment: {ex.Message}");
        }
    }

    /// <summary>
    /// 이메일을 읽음으로 표시합니다.
    /// </summary>
    [Action(
        Name = "MarkAsRead",
        Description = "이메일을 읽음으로 표시합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<Unit>> MarkAsReadAsync(
        [ActionParam(Description = "IMAP 서버", Required = true)] string imapServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "이메일 UID", Required = true)] uint emailUid,
        [ActionParam(Description = "포트")] int port = 993,
        [ActionParam(Description = "폴더")] string folder = "INBOX",
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await client.ConnectAsync(imapServer, port, true, ct);
            await client.AuthenticateAsync(username, password, ct);

            var mailFolder = await client.GetFolderAsync(folder, ct);
            await mailFolder.OpenAsync(FolderAccess.ReadWrite, ct);

            await mailFolder.AddFlagsAsync(new UniqueId(emailUid), MessageFlags.Seen, true, ct);

            await client.DisconnectAsync(true, ct);

            _logger.LogInformation("Marked email {Uid} as read", emailUid);
            return Result<Unit>.Success(Unit.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to mark email as read");
            return Error.External($"Failed to mark as read: {ex.Message}");
        }
    }

    /// <summary>
    /// 이메일을 삭제합니다.
    /// </summary>
    [Action(
        Name = "DeleteEmail",
        Description = "이메일을 휴지통으로 이동하거나 삭제합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<Unit>> DeleteEmailAsync(
        [ActionParam(Description = "IMAP 서버", Required = true)] string imapServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "이메일 UID", Required = true)] uint emailUid,
        [ActionParam(Description = "포트")] int port = 993,
        [ActionParam(Description = "폴더")] string folder = "INBOX",
        [ActionParam(Description = "영구 삭제")] bool permanent = false,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await client.ConnectAsync(imapServer, port, true, ct);
            await client.AuthenticateAsync(username, password, ct);

            var mailFolder = await client.GetFolderAsync(folder, ct);
            await mailFolder.OpenAsync(FolderAccess.ReadWrite, ct);

            if (permanent)
            {
                await mailFolder.AddFlagsAsync(new UniqueId(emailUid), MessageFlags.Deleted, true, ct);
                await mailFolder.ExpungeAsync(ct);
            }
            else
            {
                // 휴지통으로 이동 시도
                try
                {
                    var trash = client.GetFolder(SpecialFolder.Trash);
                    await mailFolder.MoveToAsync(new UniqueId(emailUid), trash, ct);
                }
                catch
                {
                    // 휴지통 못 찾으면 삭제 플래그 설정
                    await mailFolder.AddFlagsAsync(new UniqueId(emailUid), MessageFlags.Deleted, true, ct);
                }
            }

            await client.DisconnectAsync(true, ct);

            _logger.LogInformation("Deleted email {Uid}", emailUid);
            return Result<Unit>.Success(Unit.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete email");
            return Error.External($"Failed to delete email: {ex.Message}");
        }
    }

    /// <summary>
    /// IMAP 폴더 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "ListFolders",
        Description = "IMAP 메일박스의 폴더 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<FolderInfo[]>> ListFoldersAsync(
        [ActionParam(Description = "IMAP 서버", Required = true)] string imapServer,
        [ActionParam(Description = "사용자 이메일", Required = true)] string username,
        [ActionParam(Description = "비밀번호", Required = true)] string password,
        [ActionParam(Description = "포트")] int port = 993,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await client.ConnectAsync(imapServer, port, true, ct);
            await client.AuthenticateAsync(username, password, ct);

            var personal = client.GetFolder(client.PersonalNamespaces[0]);
            var folders = await GetAllFoldersAsync(personal, ct);

            await client.DisconnectAsync(true, ct);

            return Result<FolderInfo[]>.Success(folders.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list folders");
            return Error.External($"Failed to list folders: {ex.Message}");
        }
    }

    #endregion

    #region Helper Methods

    private static SearchQuery BuildSearchQuery(bool unreadOnly, string? fromFilter, string? subjectFilter, string? sinceDate)
    {
        var query = SearchQuery.All;

        if (unreadOnly)
            query = query.And(SearchQuery.NotSeen);

        if (!string.IsNullOrEmpty(fromFilter))
            query = query.And(SearchQuery.FromContains(fromFilter));

        if (!string.IsNullOrEmpty(subjectFilter))
            query = query.And(SearchQuery.SubjectContains(subjectFilter));

        if (!string.IsNullOrEmpty(sinceDate) && DateTime.TryParse(sinceDate, out var date))
            query = query.And(SearchQuery.SentSince(date));

        return query;
    }

    private static string ReplaceTemplateVariables(string template, Dictionary<string, string> variables)
    {
        foreach (var (key, value) in variables)
        {
            template = template.Replace($"{{{{{key}}}}}", value);
        }
        return template;
    }

    private async Task<List<FolderInfo>> GetAllFoldersAsync(IMailFolder folder, CancellationToken ct)
    {
        var result = new List<FolderInfo>();
        var subfolders = await folder.GetSubfoldersAsync(false, ct);

        foreach (var sub in subfolders)
        {
            await sub.OpenAsync(FolderAccess.ReadOnly, ct);
            result.Add(new FolderInfo(
                Name: sub.FullName,
                UnreadCount: sub.Unread,
                TotalCount: sub.Count
            ));
            await sub.CloseAsync(false, ct);

            result.AddRange(await GetAllFoldersAsync(sub, ct));
        }

        return result;
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Email plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region DTOs

public record EmailSendResult(bool Success, string MessageId, string Response);

public record EmailMessage(
    uint Uid,
    string From,
    string To,
    string Subject,
    DateTime Date,
    string Body,
    bool IsHtml,
    bool HasAttachments
);

public record EmailFetchResult(List<EmailMessage> Emails, int TotalCount, int FetchedCount);

public record EmailDetailResult(
    uint Uid,
    string From,
    string To,
    string Cc,
    string Subject,
    DateTime Date,
    string? TextBody,
    string? HtmlBody,
    List<AttachmentInfo> Attachments
);

public record AttachmentInfo(string FileName, string ContentType, long Size);

public record FolderInfo(string Name, int UnreadCount, int TotalCount);

#endregion
