"""明示したローカル名義でステージ済みの変更だけをコミットする。"""
import re
import subprocess

KEY = "structuralview.agentIdentity"


def _git(root, *args):
    # Git の診断には実名やメールアドレスが含まれうる。
    result = subprocess.run(["git", *args], cwd=root, capture_output=True)
    if result.returncode:
        if args[0] == "config":
            raise RuntimeError(f"リポジトリのローカル設定 {KEY} を確認してください。")
        command = "diff --cached --check" if "--check" in args else args[0]
        raise RuntimeError(f"git {command} に失敗しました（終了コード {result.returncode}）。")
    return result.stdout.removesuffix(b"\n")


def _checked_identity(root):
    expected = _git(root, "config", "--local", "--get-all", KEY)
    if not re.fullmatch(rb"[^<>\r\n]+ <[^<>\s]+>", expected):
        raise RuntimeError(f"{KEY} に Name <email> を一つだけ設定してください。")
    for role in ("AUTHOR", "COMMITTER"):
        # git var の末尾にある時刻とタイムゾーンを除く。
        if _git(root, "var", f"GIT_{role}_IDENT").rsplit(b" ", 2)[0] != expected:
            raise RuntimeError(f"Git の {role} が {KEY} と一致しません。")
    return expected


def check_identity(root):
    _checked_identity(root)


def commit(root, message):
    if not message or not message.strip() or "\0" in message:
        raise RuntimeError("コミットメッセージを確認してください。")
    if not _git(root, "diff", "--cached", "--name-only", "-z", "--"):
        raise RuntimeError("ステージした変更がありません。")
    _git(root, "diff", "--cached", "--check", "--")
    staged = _git(root, "write-tree")
    expected = _checked_identity(root)
    _git(root, "commit", "-m", message)
    try:
        # 小文字の %an 等は mailmap で置き換える前の名義を返す。
        record = _git(root, "log", "-1", "--no-show-signature", "--format=%H%x00%T%x00%an <%ae>%x00%cn <%ce>", "HEAD")
        sha, tree, *identities = record.split(b"\0")
        if _checked_identity(root) != expected or identities != [expected, expected]:
            raise RuntimeError("作成したコミットの名義が一致しません。")
        if tree != staged:
            raise RuntimeError("記録内容が検査時のステージと一致しません。")
        return sha.decode("ascii")
    except RuntimeError as error:
        raise RuntimeError(f"コミットは作成済みです。push を止め、HEAD を確認してください。{error}") from error
