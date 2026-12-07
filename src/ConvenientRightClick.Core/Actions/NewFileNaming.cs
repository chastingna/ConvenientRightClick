using System;
using System.IO;

namespace ConvenientRightClick.Core;

/// <summary>「新建文件」的文件名规则。
///
/// 基名固定 <c>new_document</c>，后缀可自定义：<c>new_document.txt</c>；
/// 重名依次 <c>new_document(1).txt</c>、<c>new_document(2).txt</c> ……
///
/// 后缀的容错：输入 <c>txt</c> 或 <c>.txt</c> 都接受 ——
/// 文件名保证**恰好一个前导点**，而扇区文案里去掉前导点。</summary>
public static class NewFileNaming
{
    /// <summary>固定基名。它是用户已经习惯的东西，所以不开成参数。</summary>
    public const string BaseName = "new_document";

    /// <summary>同名探测的上限，防极端情况下的死循环。</summary>
    private const int MaxAttempts = 10000;

    /// <summary>把用户输入规范化成「恰好一个前导点」的后缀；空输入返回空串。</summary>
    public static string NormalizeSuffix(string? suffix)                        // 规范化后缀 //
    {
        // 允许用户多打几个点，也允许前后有空格，统一收敛成 ".xxx"。
        string body = (suffix ?? string.Empty).Trim().Trim('.');
        return body.Length == 0 ? string.Empty : "." + body;
    }

    /// <summary>后缀的展示形式（去掉前导点），用于扇区文案与界面提示。</summary>
    public static string DisplaySuffix(string? suffix)                          // 后缀的展示形式 //
        => NormalizeSuffix(suffix).TrimStart('.');

    /// <summary>第 index 个候选文件名：0 用基名，其余用 基名(index)。</summary>
    public static string CandidateName(string? suffix, int index)               // 拼出候选文件名 //
    {
        string stem = index <= 0 ? BaseName : $"{BaseName}({index})";
        return stem + NormalizeSuffix(suffix);
    }

    /// <summary>在目录里找一个没被占用的名字并创建空文件。</summary>
    public static bool TryCreate(string directory, string? suffix,
                                 out string createdPath, out string error)      // 新建唯一命名文件 //
    {
        createdPath = string.Empty;
        error = string.Empty;

        try
        {
            Directory.CreateDirectory(directory);
            for (int i = 0; i < MaxAttempts; i++)
            {
                string candidate = Path.Combine(directory, CandidateName(suffix, i));

                // 文件与同名目录都要避开：目录占了也只能往后排。
                if (File.Exists(candidate) || Directory.Exists(candidate)) continue;

                // 用 File.Create 建空文件，流立刻释放，避免后续打开失败。
                using (File.Create(candidate)) { }
                createdPath = candidate;
                return true;
            }

            error = $"同名文件太多（到 {CandidateName(suffix, MaxAttempts - 1)} 都被占用了）";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
