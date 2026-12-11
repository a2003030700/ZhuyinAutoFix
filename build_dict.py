# -*- coding: utf-8 -*-
"""
Build a comprehensive, Taiwan Traditional Chinese (zh-TW) Bopomofo dictionary
for ZhuyinAutoFix.

Output format (zhuyin_dict.tsv, UTF-8 without BOM):
  <zhuyin_keys_separated_by_pipe>\t<traditional_chinese>\t<score>

Each syllable in zhuyin_keys is normalized as:
  <bopomofo_symbols><tone_mark>
where tone_mark is:
  ""  (empty) for 1st tone (space key)
  "ˊ" for 2nd tone (6 key)
  "ˇ" for 3rd tone (3 key)
  "ˋ" for 4th tone (4 key)
  "˙" for neutral tone (7 key)
"""

import gzip
import os
import re
from collections import defaultdict
import opencc
import pypinyin
from pypinyin import Style, pinyin
from wordfreq import top_n_list, zipf_frequency

# Standard Daqian Zhuyin valid symbols
INITIALS = set("ㄅㄆㄇㄈㄉㄊㄋㄌㄍㄎㄏㄐㄑㄒㄓㄔㄕㄖㄗㄘㄙ")
MEDIALS = set("ㄧㄨㄩ")
RIMES = set("ㄚㄛㄜㄝㄞㄟㄠㄡㄢㄣㄤㄥㄦ")
TONES = set("ˊˇˋ˙")
VALID_BOPOMOFO = INITIALS | MEDIALS | RIMES | TONES

HAN_RE = re.compile(r"^[\u4e00-\u9fff]+$")


def normalize_bopomofo(syl: str) -> str:
    """Normalize pypinyin BOPOMOFO output so tone mark is always at the end."""
    if not syl:
        return ""
    # pypinyin puts '˙' at the start (e.g. '˙ㄉㄜ'); normalize to end ('ㄉㄜ˙')
    if syl.startswith("˙"):
        syl = syl[1:] + "˙"
    # Validate symbols
    if any(ch not in VALID_BOPOMOFO for ch in syl):
        return ""
    # Strip trailing tone to inspect body
    tone = ""
    if syl[-1] in TONES:
        tone = syl[-1]
        body = syl[:-1]
    else:
        body = syl
    if not body:
        return ""
    return body + tone


def word_to_zhuyin_list(word: str):
    """Return list of normalized Zhuyin syllables for a Chinese word."""
    res = pinyin(word, style=Style.BOPOMOFO, heteronym=False, errors="ignore")
    if len(res) != len(word):
        return None
    out = []
    for item in res:
        if not item:
            return None
        norm = normalize_bopomofo(item[0])
        if not norm:
            return None
        out.append(norm)
    return out


# High-priority Taiwan Traditional Chinese single-char overrides (most intuitive defaults)
SINGLE_OVERRIDES = {
    "ㄧ": "一",
    "ㄅㄨˋ": "不",
    "ㄉㄜ˙": "的",
    "ㄌㄜ˙": "了",
    "ㄕˋ": "是",
    "ㄨㄛˇ": "我",
    "ㄋㄧˇ": "你",
    "ㄊㄚ": "他",
    "ㄗㄞˋ": "在",
    "ㄧㄡˇ": "有",
    "ㄓㄜˋ": "這",
    "ㄋㄚˋ": "那",
    "ㄍㄜ˙": "個",
    "ㄍㄜˋ": "個",
    "ㄇㄣ˙": "們",
    "ㄇㄜ˙": "麼",
    "ㄕㄣˊ": "什",
    "ㄏㄠˇ": "好",
    "ㄉㄚˋ": "大",
    "ㄒㄧㄠˇ": "小",
    "ㄖㄣˊ": "人",
    "ㄉㄡ": "都",
    "ㄧㄠˋ": "要",
    "ㄏㄨㄟˋ": "會",
    "ㄎㄜˇ": "可",
    "ㄧˇ": "以",
    "ㄏㄣˇ": "很",
    "ㄇㄟˊ": "沒",
    "ㄉㄠˋ": "到",
    "ㄕㄨㄛ": "說",
    "ㄑㄩˋ": "去",
    "ㄌㄞˊ": "來",
    "ㄎㄢˋ": "看",
    "ㄒㄧㄤˇ": "想",
    "ㄋㄥˊ": "能",
    "ㄐㄧㄡˋ": "就",
    "ㄧㄝˇ": "也",
    "ㄏㄞˊ": "還",
    "ㄉㄢˋ": "但",
    "ㄏㄜˊ": "和",
    "ㄏㄢˋ": "和",
    "ㄍㄣ": "跟",
    "ㄅㄚˇ": "把",
    "ㄅㄟˋ": "被",
    "ㄖㄤˋ": "讓",
    "ㄍㄟˇ": "給",
    "ㄉㄨㄟˋ": "對",
    "ㄘㄨㄛˋ": "錯",
    "ㄗㄨㄛˋ": "做",
    "ㄧㄥ": "英",
    "ㄨㄣˊ": "文",
    "ㄓㄨㄥ": "中",
    "ㄌㄨㄢˋ": "亂",
    "ㄇㄚˇ": "碼",
    "ㄇㄚ˙": "嗎",
    "ㄋㄜ˙": "呢",
    "ㄅㄚ˙": "吧",
    "ㄚ˙": "啊",
    "ㄗ˙": "子",
    "ㄉㄚˇ": "打",
    "ㄗˋ": "字",
    "ㄕˊ": "時",
    "ㄨㄟˋ": "為",
    "ㄧㄣ": "因",
    "ㄙㄨㄛˇ": "所",
    "ㄖㄨˊ": "如",
    "ㄍㄨㄛˇ": "果",
    "ㄓㄨˋ": "注",
    "ㄕㄟˊ": "誰",
    "ㄕㄨㄟˊ": "誰",
    "ㄋㄚˇ": "哪",
    "ㄗㄣˇ": "怎",
    "ㄇㄤˊ": "忙",
    "ㄑㄧㄢˊ": "前",
    "ㄏㄡˋ": "後",
    "ㄕㄤˋ": "上",
    "ㄒㄧㄚˋ": "下",
    "ㄌㄧˇ": "裡",
    "ㄨㄞˋ": "外",
    "ㄉㄨㄛ": "多",
    "ㄕㄠˇ": "少",
    "ㄊㄞˋ": "太",
    "ㄗㄨㄟˋ": "最",
    "ㄍㄥˋ": "更",
    "ㄧㄡˋ": "又",
    "ㄘㄞˊ": "才",
    "ㄓˇ": "只",
    "ㄅㄧㄝˊ": "別",
    "ㄑㄧㄥˇ": "請",
    "ㄒㄧㄝˋ": "謝",
    "ㄨㄣˋ": "問",
    "ㄊㄧˊ": "題",
    "ㄉㄨㄟ": "堆",
}

# High-priority Taiwan everyday & tech phrases (ensuring TW wording & readings)
TW_PHRASES = [
    ("什麼", ["ㄕㄣˊ", "ㄇㄜ˙"], 9.5),
    ("什麼", ["ㄕㄜˊ", "ㄇㄜ˙"], 9.5),
    ("怎麼", ["ㄗㄣˇ", "ㄇㄜ˙"], 9.2),
    ("為什麼", ["ㄨㄟˋ", "ㄕㄣˊ", "ㄇㄜ˙"], 9.2),
    ("因為", ["ㄧㄣ", "ㄨㄟˋ"], 9.0),
    ("所以", ["ㄙㄨㄛˇ", "ㄧˇ"], 9.0),
    ("可以", ["ㄎㄜˇ", "ㄧˇ"], 9.2),
    ("但是", ["ㄉㄢˋ", "ㄕˋ"], 9.0),
    ("如果", ["ㄖㄨˊ", "ㄍㄨㄛˇ"], 9.0),
    ("沒有", ["ㄇㄟˊ", "ㄧㄡˇ"], 9.3),
    ("不要", ["ㄅㄨˋ", "ㄧㄠˋ"], 9.0),
    ("不是", ["ㄅㄨˋ", "ㄕˋ"], 9.2),
    ("不會", ["ㄅㄨˋ", "ㄏㄨㄟˋ"], 9.0),
    ("不知道", ["ㄅㄨˋ", "ㄓ", "ㄉㄠˋ"], 9.2),
    ("知道", ["ㄓ", "ㄉㄠˋ"], 9.0),
    ("覺得", ["ㄐㄩㄝˊ", "ㄉㄜ˙"], 9.0),
    ("時候", ["ㄕˊ", "ㄏㄡˋ"], 9.0),
    ("的時候", ["ㄉㄜ˙", "ㄕˊ", "ㄏㄡˋ"], 9.2),
    ("我們", ["ㄨㄛˇ", "ㄇㄣ˙"], 9.3),
    ("你們", ["ㄋㄧˇ", "ㄇㄣ˙"], 9.0),
    ("他們", ["ㄊㄚ", "ㄇㄣ˙"], 9.0),
    ("這個", ["ㄓㄜˋ", "ㄍㄜ˙"], 9.2),
    ("這個", ["ㄓㄜˋ", "ㄍㄜˋ"], 9.0),
    ("那個", ["ㄋㄚˋ", "ㄍㄜ˙"], 9.2),
    ("那個", ["ㄋㄚˋ", "ㄍㄜˋ"], 9.0),
    ("一個", ["ㄧ", "ㄍㄜ˙"], 9.2),
    ("一個", ["ㄧ", "ㄍㄜˋ"], 9.0),
    ("一樣", ["ㄧ", "ㄧㄤˋ"], 9.0),
    ("一起", ["ㄧ", "ㄑㄧˇ"], 9.0),
    ("一下", ["ㄧ", "ㄒㄧㄚˋ"], 9.0),
    ("一點", ["ㄧ", "ㄉㄧㄢˇ"], 9.0),
    ("一直", ["ㄧ", "ㄓˊ"], 9.0),
    ("一定", ["ㄧ", "ㄉㄧㄥˋ"], 9.0),
    ("一大堆", ["ㄧ", "ㄉㄚˋ", "ㄉㄨㄟ"], 8.5),
    ("你好", ["ㄋㄧˇ", "ㄏㄠˇ"], 9.0),
    ("大家", ["ㄉㄚˋ", "ㄐㄧㄚ"], 9.0),
    ("謝謝", ["ㄒㄧㄝˋ", "ㄒㄧㄝ˙"], 9.0),
    ("謝謝", ["ㄒㄧㄝˋ", "ㄒㄧㄝˋ"], 9.0),
    ("對不起", ["ㄉㄨㄟˋ", "ㄅㄨˋ", "ㄑㄧˇ"], 9.0),
    ("不好意思", ["ㄅㄨˋ", "ㄏㄠˇ", "ㄧˋ", "ㄙ˙"], 9.0),
    ("不好意思", ["ㄅㄨˋ", "ㄏㄠˇ", "ㄧˋ", "ㄙ"], 9.0),
    ("沒關係", ["ㄇㄟˊ", "ㄍㄨㄢ", "ㄒㄧ"], 9.0),
    ("沒問題", ["ㄇㄟˊ", "ㄨㄣˋ", "ㄊㄧˊ"], 9.0),
    ("現在", ["ㄒㄧㄢˋ", "ㄗㄞˋ"], 9.2),
    ("已經", ["ㄧˇ", "ㄐㄧㄥ"], 9.0),
    ("應該", ["ㄧㄥ", "ㄍㄞ"], 9.0),
    ("還是", ["ㄏㄞˊ", "ㄕˋ"], 9.0),
    ("其實", ["ㄑㄧˊ", "ㄕˊ"], 9.0),
    ("可能", ["ㄎㄜˇ", "ㄋㄥˊ"], 9.0),
    ("需要", ["ㄒㄩ", "ㄧㄠˋ"], 9.0),
    ("希望", ["ㄒㄧ", "ㄨㄤˋ"], 9.0),
    ("真的", ["ㄓㄣ", "ㄉㄜ˙"], 9.0),
    ("非常", ["ㄈㄟ", "ㄔㄤˊ"], 9.0),
    ("問題", ["ㄨㄣˋ", "ㄊㄧˊ"], 9.0),
    ("今天", ["ㄐㄧㄣ", "ㄊㄧㄢ"], 9.0),
    ("明天", ["ㄇㄧㄥˊ", "ㄊㄧㄢ"], 9.0),
    ("昨天", ["ㄗㄨㄛˊ", "ㄊㄧㄢ"], 9.0),
    ("中文", ["ㄓㄨㄥ", "ㄨㄣˊ"], 9.2),
    ("英文", ["ㄧㄥ", "ㄨㄣˊ"], 9.2),
    ("亂碼", ["ㄌㄨㄢˋ", "ㄇㄚˇ"], 9.0),
    ("輸入法", ["ㄕㄨ", "ㄖㄨˋ", "ㄈㄚˇ"], 9.2),
    ("切換", ["ㄑㄧㄝ", "ㄏㄨㄢˋ"], 9.0),
    ("忘記", ["ㄨㄤˋ", "ㄐㄧˋ"], 9.0),
    ("打字", ["ㄉㄚˇ", "ㄗˋ"], 9.0),
    ("注音", ["ㄓㄨˋ", "ㄧㄣ"], 9.0),
    ("符號", ["ㄈㄨˊ", "ㄏㄠˋ"], 8.8),
    ("鍵盤", ["ㄐㄧㄢˋ", "ㄆㄢˊ"], 9.0),
    ("程式", ["ㄔㄥˊ", "ㄕˋ"], 9.2),
    ("自動", ["ㄗˋ", "ㄉㄨㄥˋ"], 9.0),
    ("偵測", ["ㄓㄣ", "ㄘㄜˋ"], 8.8),
    ("出現", ["ㄔㄨ", "ㄒㄧㄢˋ"], 9.0),
    ("電腦", ["ㄉㄧㄢˋ", "ㄋㄠˇ"], 9.2),
    ("手機", ["ㄕㄡˇ", "ㄐㄧ"], 9.2),
    ("網路", ["ㄨㄤˇ", "ㄌㄨˋ"], 9.2),
    ("軟體", ["ㄖㄨㄢˇ", "ㄊㄧˇ"], 9.0),
    ("硬體", ["ㄧㄥˋ", "ㄊㄧˇ"], 8.8),
    ("系統", ["ㄒㄧˋ", "ㄊㄨㄥˇ"], 9.0),
    ("檔案", ["ㄉㄤˇ", "ㄢˋ"], 9.0),
    ("資料", ["ㄗ", "ㄌㄧㄠˋ"], 9.0),
    ("畫面", ["ㄏㄨㄚˋ", "ㄇㄧㄢˋ"], 8.8),
    ("設定", ["ㄕㄜˋ", "ㄉㄧㄥˋ"], 9.0),
    ("功能", ["ㄍㄨㄥ", "ㄋㄥˊ"], 9.0),
    ("結果", ["ㄐㄧㄝˊ", "ㄍㄨㄛˇ"], 9.0),
    ("內容", ["ㄋㄟˋ", "ㄖㄨㄥˊ"], 9.0),
    ("輸出", ["ㄕㄨ", "ㄔㄨ"], 8.8),
    ("輸入", ["ㄕㄨ", "ㄖㄨˋ"], 8.8),
    ("對應", ["ㄉㄨㄟˋ", "ㄧㄥˋ"], 8.8),
    ("發生", ["ㄈㄚ", "ㄕㄥ"], 9.0),
    ("常用", ["ㄔㄤˊ", "ㄩㄥˋ"], 8.8),
    ("垃圾", ["ㄌㄜˋ", "ㄙㄜˋ"], 8.8),
    ("發現", ["ㄈㄚ", "ㄒㄧㄢˋ"], 9.0),
    ("開始", ["ㄎㄞ", "ㄕˇ"], 9.0),
    ("結束", ["ㄐㄧㄝˊ", "ㄕㄨˋ"], 9.0),
    ("完成", ["ㄨㄢˊ", "ㄔㄥˊ"], 9.0),
    ("確認", ["ㄑㄩㄝˋ", "ㄖㄣˋ"], 9.0),
    ("測試", ["ㄘㄜˋ", "ㄕˋ"], 9.0),
    ("下載", ["ㄒㄧㄚˋ", "ㄗㄞˇ"], 9.0),
    ("上傳", ["ㄕㄤˋ", "ㄔㄨㄢˊ"], 8.8),
    ("複製", ["ㄈㄨˋ", "ㄓˋ"], 8.8),
    ("貼上", ["ㄊㄧㄝ", "ㄕㄤˋ"], 8.8),
    ("刪除", ["ㄕㄢ", "ㄔㄨˊ"], 8.8),
    ("修改", ["ㄒㄧㄡ", "ㄍㄞˇ"], 8.8),
    ("儲存", ["ㄔㄨˇ", "ㄘㄨㄣˊ"], 8.8),
    ("開啟", ["ㄎㄞ", "ㄑㄧˇ"], 8.8),
    ("關閉", ["ㄍㄨㄢ", "ㄅㄧˋ"], 8.8),
    ("視窗", ["ㄕˋ", "ㄔㄨㄤ"], 8.8),
    ("滑鼠", ["ㄏㄨㄚˊ", "ㄕㄨˇ"], 8.8),
    ("螢幕", ["ㄧㄥˊ", "ㄇㄨˋ"], 8.8),
    ("密碼", ["ㄇㄧˋ", "ㄇㄚˇ"], 8.8),
    ("帳號", ["ㄓㄤˋ", "ㄏㄠˋ"], 8.8),
    ("登入", ["ㄉㄥ", "ㄖㄨˋ"], 8.8),
    ("留言", ["ㄌㄧㄡˊ", "ㄧㄢˊ"], 8.8),
    ("訊息", ["ㄒㄩㄣˋ", "ㄒㄧˊ"], 8.8),
    ("訊息", ["ㄒㄩㄣˋ", "ㄒㄧ"], 8.8),
    ("聯絡", ["ㄌㄧㄢˊ", "ㄌㄨㄛˋ"], 8.8),
    ("時間", ["ㄕˊ", "ㄐㄧㄢ"], 9.2),
    ("地方", ["ㄉㄧˋ", "ㄈㄤ"], 9.0),
    ("東西", ["ㄉㄨㄥ", "ㄒㄧ"], 9.0),
    ("事情", ["ㄕˋ", "ㄑㄧㄥˊ"], 9.0),
    ("工作", ["ㄍㄨㄥ", "ㄗㄨㄛˋ"], 9.0),
    ("公司", ["ㄍㄨㄥ", "ㄙ"], 9.0),
    ("老師", ["ㄌㄠˇ", "ㄕ"], 9.0),
    ("同學", ["ㄊㄨㄥˊ", "ㄒㄩㄝˊ"], 9.0),
    ("朋友", ["ㄆㄥˊ", "ㄧㄡˇ"], 9.0),
    ("家人", ["ㄐㄧㄚ", "ㄖㄣˊ"], 8.8),
    ("台灣", ["ㄊㄞˊ", "ㄨㄢ"], 9.0),
    ("台北", ["ㄊㄞˊ", "ㄅㄟˇ"], 8.8),
    ("吃飯", ["ㄔ", "ㄈㄢˋ"], 8.8),
    ("睡覺", ["ㄕㄨㄟˋ", "ㄐㄧㄠˋ"], 8.8),
    ("回家", ["ㄏㄨㄟˊ", "ㄐㄧㄚ"], 8.8),
    ("出門", ["ㄔㄨ", "ㄇㄣˊ"], 8.8),
    ("上班", ["ㄕㄤˋ", "ㄅㄢ"], 8.8),
    ("下班", ["ㄒㄧㄚˋ", "ㄅㄢ"], 8.8),
    ("上課", ["ㄕㄤˋ", "ㄎㄜˋ"], 8.8),
    ("下課", ["ㄒㄧㄚˋ", "ㄎㄜˋ"], 8.8),
    ("會議", ["ㄏㄨㄟˋ", "ㄧˋ"], 8.8),
    ("開會", ["ㄎㄞ", "ㄏㄨㄟˋ"], 8.8),
    ("報告", ["ㄅㄠˋ", "ㄍㄠˋ"], 8.8),
    ("專案", ["ㄓㄨㄢ", "ㄢˋ"], 8.8),
    ("幫忙", ["ㄅㄤ", "ㄇㄤˊ"], 9.0),
    ("麻煩", ["ㄇㄚˊ", "ㄈㄢˊ"], 8.8),
    ("喜歡", ["ㄒㄧˇ", "ㄏㄨㄢ"], 9.0),
    ("開心", ["ㄎㄞ", "ㄒㄧㄣ"], 8.8),
    ("難過", ["ㄋㄢˊ", "ㄍㄨㄛˋ"], 8.8),
    ("生氣", ["ㄕㄥ", "ㄑㄧˋ"], 8.8),
    ("擔心", ["ㄉㄢ", "ㄒㄧㄣ"], 8.8),
    ("緊張", ["ㄐㄧㄣˇ", "ㄓㄤ"], 8.8),
    ("奇怪", ["ㄑㄧˊ", "ㄍㄨㄞˋ"], 8.8),
    ("厲害", ["ㄌㄧˋ", "ㄏㄞˋ"], 8.8),
    ("有趣", ["ㄧㄡˇ", "ㄑㄩˋ"], 8.8),
    ("重要", ["ㄓㄨㄥˋ", "ㄧㄠˋ"], 9.0),
    ("簡單", ["ㄐㄧㄢˇ", "ㄉㄢ"], 9.0),
    ("複雜", ["ㄈㄨˋ", "ㄗㄚˊ"], 8.8),
    ("清楚", ["ㄑㄧㄥ", "ㄔㄨˇ"], 8.8),
    ("確定", ["ㄑㄩㄝˋ", "ㄉㄧㄥˋ"], 9.0),
    ("準備", ["ㄓㄨㄣˇ", "ㄅㄟˋ"], 9.0),
    ("處理", ["ㄔㄨˇ", "ㄌㄧˇ"], 9.0),
    ("解決", ["ㄐㄧㄝˇ", "ㄐㄩㄝˊ"], 9.0),
    ("討論", ["ㄊㄠˇ", "ㄌㄨㄣˋ"], 8.8),
    ("研究", ["ㄧㄢˊ", "ㄐㄧㄡˋ"], 8.8),
    ("說明", ["ㄕㄨㄛ", "ㄇㄧㄥˊ"], 8.8),
    ("介紹", ["ㄐㄧㄝˋ", "ㄕㄠˋ"], 8.8),
    ("建議", ["ㄐㄧㄢˋ", "ㄧˋ"], 8.8),
    ("方法", ["ㄈㄤ", "ㄈㄚˇ"], 9.0),
    ("機會", ["ㄐㄧ", "ㄏㄨㄟˋ"], 9.0),
    ("原因", ["ㄩㄢˊ", "ㄧㄣ"], 9.0),
    ("關係", ["ㄍㄨㄢ", "ㄒㄧ"], 9.0),
    ("影響", ["ㄧㄥˇ", "ㄒㄧㄤˇ"], 9.0),
    ("經驗", ["ㄐㄧㄥ", "ㄧㄢˋ"], 8.8),
    ("情況", ["ㄑㄧㄥˊ", "ㄎㄨㄤˋ"], 9.0),
    ("環境", ["ㄏㄨㄢˊ", "ㄐㄧㄥˋ"], 8.8),
    ("工具", ["ㄍㄨㄥ", "ㄐㄩˋ"], 8.8),
    ("版本", ["ㄅㄢˇ", "ㄅㄣˇ"], 8.8),
    ("更新", ["ㄍㄥ", "ㄒㄧㄣ"], 8.8),
    ("安裝", ["ㄢ", "ㄓㄨㄤ"], 8.8),
    ("執行", ["ㄓˊ", "ㄒㄧㄥˊ"], 8.8),
    ("錯誤", ["ㄘㄨㄛˋ", "ㄨˋ"], 8.8),
    ("正常", ["ㄓㄥˋ", "ㄔㄤˊ"], 8.8),
    ("成功", ["ㄔㄥˊ", "ㄍㄨㄥ"], 9.0),
    ("失敗", ["ㄕ", "ㄅㄞˋ"], 8.8),
    ("需要", ["ㄒㄩ", "ㄧㄠˋ"], 9.0),
    ("直接", ["ㄓˊ", "ㄐㄧㄝ"], 9.0),
    ("突然", ["ㄊㄨˊ", "ㄖㄢˊ"], 8.8),
    ("完全", ["ㄨㄢˊ", "ㄑㄩㄢˊ"], 9.0),
    ("本來", ["ㄅㄣˇ", "ㄌㄞˊ"], 8.8),
    ("原本", ["ㄩㄢˊ", "ㄅㄣˇ"], 8.8),
    ("最近", ["ㄗㄨㄟˋ", "ㄐㄧㄣˋ"], 9.0),
    ("以後", ["ㄧˇ", "ㄏㄡˋ"], 9.0),
    ("以前", ["ㄧˇ", "ㄑㄧㄢˊ"], 9.0),
    ("剛剛", ["ㄍㄤ", "ㄍㄤ"], 9.0),
    ("馬上", ["ㄇㄚˇ", "ㄕㄤˋ"], 8.8),
    ("比較", ["ㄅㄧˇ", "ㄐㄧㄠˋ"], 9.0),
    ("大概", ["ㄉㄚˋ", "ㄍㄞˋ"], 8.8),
    ("差不多", ["ㄔㄚ", "ㄅㄨˋ", "ㄉㄨㄛ"], 8.8),
    ("沒辦法", ["ㄇㄟˊ", "ㄅㄢˋ", "ㄈㄚˇ"], 9.0),
    ("怎麼辦", ["ㄗㄣˇ", "ㄇㄜ˙", "ㄅㄢˋ"], 9.0),
]


def main():
    cc = opencc.OpenCC("s2twp")

    # Map: zhuyin_key -> (best_word, best_score)
    best_single = {}
    best_phrase = {}

    # 1) Enumerate ALL CJK Unified Ideographs in pypinyin's dictionary so we don't miss ANY valid Mandarin syllable!
    from pypinyin.constants import PINYIN_DICT
    for cp in PINYIN_DICT.keys():
        ch = chr(cp)
        if not HAN_RE.match(ch):
            continue
        tw_ch = cc.convert(ch)
        if len(tw_ch) != 1 or not HAN_RE.match(tw_ch):
            continue
        freq = max(zipf_frequency(tw_ch, "zh"), zipf_frequency(ch, "zh"))
        # Prefer characters that are already Traditional (same after s2twp)
        if tw_ch == ch:
            freq += 0.15
        heteronyms = pinyin(tw_ch, style=Style.BOPOMOFO, heteronym=True, errors="ignore")
        if not heteronyms:
            continue
        for idx, raw_syl in enumerate(heteronyms[0]):
            norm = normalize_bopomofo(raw_syl)
            if not norm:
                continue
            # Slight penalty for secondary readings so primary readings win
            score = freq - (0.6 if idx > 0 else 0.0)
            prev = best_single.get(norm)
            if prev is None or score > prev[1]:
                best_single[norm] = (tw_ch, score)

    # Apply single-char overrides
    for syl, ch in SINGLE_OVERRIDES.items():
        best_single[syl] = (ch, 10.0)

    # 2) Build top Traditional Chinese 2..4 character phrases from wordfreq
    top_words = top_n_list("zh", 45000)
    for w in top_words:
        if not (2 <= len(w) <= 4) or not HAN_RE.match(w):
            continue
        tw = cc.convert(w)
        if not (2 <= len(tw) <= 4) or not HAN_RE.match(tw):
            continue
        freq = max(zipf_frequency(w, "zh"), zipf_frequency(tw, "zh"))
        if freq < 2.8:
            continue
        syls = word_to_zhuyin_list(tw)
        if not syls:
            continue
        key = "|".join(syls)
        prev = best_phrase.get(key)
        if prev is None or freq > prev[1]:
            best_phrase[key] = (tw, freq)

    # Apply curated Taiwan phrases
    for tw, syls, score in TW_PHRASES:
        key = "|".join(syls)
        best_phrase[key] = (tw, score)

    # Write TSV
    out_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "zhuyin_dict.tsv")
    lines = []
    for syl in sorted(best_single.keys()):
        ch, score = best_single[syl]
        lines.append(f"{syl}\t{ch}\t{score:.2f}")
    for key in sorted(best_phrase.keys()):
        word, score = best_phrase[key]
        lines.append(f"{key}\t{word}\t{score:.2f}")

    content = "\n".join(lines) + "\n"
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)
    gz_path = out_path + ".gz"
    with gzip.open(gz_path, "wb", compresslevel=9) as gz:
        gz.write(content.encode("utf-8"))

    print(f"Generated {out_path} ({os.path.getsize(out_path)/1024:.1f} KB) and {gz_path} ({os.path.getsize(gz_path)/1024:.1f} KB)")
    print(f"  Single syllables: {len(best_single)}")
    print(f"  Phrases (2-4 chars): {len(best_phrase)}")
    print(f"  Total entries: {len(lines)}")
    print("Sample checks:")
    for test in ["ㄧ", "ㄉㄚˋ", "ㄉㄨㄟˋ", "ㄧㄥ|ㄨㄣˊ", "ㄌㄨㄢˋ|ㄇㄚˇ", "ㄕㄣˊ|ㄇㄜ˙", "ㄋㄧˇ|ㄏㄠˇ", "ㄉㄚˇ|ㄗˋ", "ㄕㄨ|ㄖㄨˋ|ㄈㄚˇ", "ㄔㄥˊ|ㄕˋ"]:
        val = best_single.get(test) or best_phrase.get(test)
        print(f"  {test} => {val}")


if __name__ == "__main__":
    main()
