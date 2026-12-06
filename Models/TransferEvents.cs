using System;

namespace paradrop.Models;

/// <summary>开始接收某个传输。</summary>
public sealed record ReceiveStarted(
    Guid Id,
    string SenderId,
    string Sender,
    string? FileName,
    long Size,
    bool IsText,
    bool IsFolder = false);

/// <summary>接收进度。</summary>
public sealed record ReceiveProgress(Guid Id, long Received, long Total);

/// <summary>接收结束（成功或失败）。</summary>
public sealed record ReceiveCompleted(
    Guid Id,
    string SenderId,
    string Sender,
    string? FileName,
    long Size,
    string? SavedPath,
    string? Text,
    bool IsText,
    string? Error,
    bool IsFolder = false);
