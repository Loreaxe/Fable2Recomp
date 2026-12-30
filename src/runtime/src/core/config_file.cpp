#include "core/config_file.h"

#include <cstddef>
#include <cstdint>
#include <fstream>
#include <iterator>
#include <optional>
#include <set>
#include <system_error>
#include <utility>
#include <vector>

#include <toml++/toml.hpp>

namespace refii::settings {
namespace {

constexpr std::string_view kOnline = "rexnet.enabled";

std::string_view Trimmed(std::string_view text) {
  const size_t first = text.find_first_not_of(" \t\r\n");
  if (first == std::string_view::npos) {
    return {};
  }
  return text.substr(first, text.find_last_not_of(" \t\r\n") - first + 1);
}

/// The key of a line with its parts trimmed and out of their quotes. Empty when it is no plain key.
std::string PlainKey(std::string_view text) {
  std::string key;
  while (true) {
    const size_t dot = text.find('.');
    std::string_view part = Trimmed(text.substr(0, dot));
    if (part.size() >= 2 && (part.front() == '"' || part.front() == '\'') && part.back() == part.front()) {
      part = part.substr(1, part.size() - 2);
    }
    if (part.empty() ||
        part.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-") !=
            std::string_view::npos) {
      return {};
    }
    key += part;
    if (dot == std::string_view::npos) {
      return key;
    }
    key += '.';
    text.remove_prefix(dot + 1);
  }
}

std::string Lower(std::string_view text) {
  std::string lower(text);
  for (char& c : lower) {
    c = c >= 'A' && c <= 'Z' ? static_cast<char>(c + ('a' - 'A')) : c;
  }
  return lower;
}

/// On only when it plainly says so. A value nobody can read is an "off".
bool SaysOn(std::string_view value) {
  value = Trimmed(value.substr(0, value.find('#')));
  if (value.size() >= 2 && (value.front() == '"' || value.front() == '\'') && value.back() == value.front()) {
    value = value.substr(1, value.size() - 2);
  }
  const std::string lower = Lower(value);
  return lower == "true" || lower == "1";
}

struct Line {
  std::string_view text;       ///< With its line end.
  std::string name;            ///< The RexNet setting in the old spelling. Empty for every other line.
  std::string_view value;      ///< What follows the equals sign, with its comment.
  bool old_spelling = false;
  bool rexnet_header = false;  ///< `[rexnet]`
};

/// Nothing when the text has a form this does not know.
std::optional<std::vector<Line>> ReadLines(std::string_view text, size_t& first_table) {
  // A string over several lines may hold anything.
  if (text.find("\"\"\"") != std::string_view::npos || text.find("'''") != std::string_view::npos) {
    return std::nullopt;
  }
  std::vector<Line> lines;
  first_table = std::string_view::npos;
  std::string table;
  while (!text.empty()) {
    const size_t newline = text.find('\n');
    Line line;
    line.text = text.substr(0, newline == std::string_view::npos ? text.size() : newline + 1);
    text.remove_prefix(line.text.size());
    std::string_view content = line.text;
    if (lines.empty() && content.starts_with("\xEF\xBB\xBF")) {
      content.remove_prefix(3);
    }
    content = Trimmed(content);
    if (content.starts_with('[')) {
      if (first_table == std::string_view::npos) {
        first_table = lines.size();
      }
      const size_t end = content.find(']');
      table = content.starts_with("[[") || end == std::string_view::npos
                  ? std::string("?")
                  : PlainKey(content.substr(1, end - 1));
      if (table.empty()) {
        table = "?";
      }
      if (table.starts_with("rexnet.")) {
        return std::nullopt;
      }
      line.rexnet_header = table == "rexnet";
    } else if (const size_t equals = content.find('=');
               !content.empty() && content.front() != '#' && equals != std::string_view::npos) {
      std::string key = PlainKey(content.substr(0, equals));
      if (table == "rexnet") {
        if (key.empty() || key.find('.') != std::string::npos) {
          return std::nullopt;
        }
        key = "rexnet." + key;
      } else if (!table.empty()) {
        key.clear();
      }
      line.old_spelling = key == "rexnet" || key.starts_with("rexnet_");
      if (line.old_spelling || key.starts_with("rexnet.")) {
        line.name = key == kOnline ? std::string("rexnet") : key;
        if (const size_t dot = line.name.find('.'); dot != std::string::npos) {
          line.name[dot] = '_';
          if (line.name.find('.') != std::string::npos) {
            return std::nullopt;
          }
        }
        // From the line itself, so that the value and its comment keep their bytes.
        line.value = line.text.substr(line.text.find('=') + 1);
        if (Trimmed(line.value).starts_with('{') || Trimmed(line.value).starts_with('[')) {
          return std::nullopt;
        }
      }
    }
    lines.push_back(std::move(line));
  }
  return lines;
}

std::optional<std::string> ReadText(const std::filesystem::path& file) {
  std::ifstream in(file, std::ios::binary);
  if (!in.is_open()) {
    return std::nullopt;
  }
  std::string text((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
  if (in.bad()) {
    return std::nullopt;
  }
  return text;
}

/// Beside the file first and then in its place, so that a full disk costs nothing.
bool ReplaceText(const std::filesystem::path& file, std::string_view text) {
  std::error_code error;
  // A link stays a link.
  std::filesystem::path target = std::filesystem::canonical(file, error);
  if (error) {
    target = file;
  }
  std::filesystem::path fresh = target;
  fresh += ".new";
  {
    std::ofstream out(fresh, std::ios::binary | std::ios::trunc);
    out.write(text.data(), static_cast<std::streamsize>(text.size()));
    out.flush();
    if (!out.good()) {
      out.close();
      std::filesystem::remove(fresh, error);
      return false;
    }
  }
  const std::filesystem::perms rights = std::filesystem::status(target, error).permissions();
  if (!error) {
    std::filesystem::permissions(fresh, rights, error);
  }
  std::filesystem::rename(fresh, target, error);
  if (error) {
    std::error_code ignored;
    std::filesystem::remove(fresh, ignored);
    return false;
  }
  return true;
}

/// Whether the file says on, off or neither, as the SDK reads a switch. Nothing said is fine.
bool IsPlainSwitch(const toml::table& root) {
  toml::node_view<const toml::node> stated = root["rexnet"];
  if (stated.is_table()) {
    stated = stated["enabled"];
  }
  if (!stated || stated.is_boolean()) {
    return true;
  }
  std::string text;
  if (const auto number = stated.value_exact<int64_t>()) {
    text = std::to_string(*number);
  } else if (const auto word = stated.value_exact<std::string>()) {
    text = Lower(*word);
  }
  return text == "1" || text == "0" || text == "true" || text == "false";
}

ConfigFile Judge(std::string_view text, std::string& problem) {
  toml::table root;
  const auto broken = [&problem](const toml::parse_error& error) {
    problem = std::string(error.description()) + " (line " + std::to_string(error.source().begin.line) + ")";
    return ConfigFile::kBroken;
  };
#if TOML_EXCEPTIONS
  try {
    root = toml::parse(text);
  } catch (const toml::parse_error& error) {
    return broken(error);
  }
#else
  toml::parse_result parsed = toml::parse(text);
  if (!parsed) {
    return broken(parsed.error());
  }
  root = std::move(parsed).table();
#endif
  if (!IsPlainSwitch(root)) {
    problem = "the value of its RexNet switch is neither true nor false";
    return ConfigFile::kUnclearSwitch;
  }
  return ConfigFile::kReadable;
}

}  // namespace

std::string MergeRexNetSpellings(std::string_view text) {
  size_t first_table = 0;
  const auto lines = ReadLines(text, first_table);
  if (!lines) {
    return std::string(text);
  }

  bool on = true;
  size_t new_spelling = 0;
  size_t switches = 0;
  bool old_spelling = false;
  std::set<std::string_view> old_names;
  for (const Line& line : *lines) {
    new_spelling += line.rexnet_header || (!line.name.empty() && !line.old_spelling);
    if (line.old_spelling) {
      old_spelling = true;
      old_names.insert(line.name);
    }
    if (line.name == "rexnet") {
      ++switches;
      on = on && SaysOn(line.value);
    }
  }
  if (switches < 2 && (new_spelling == 0 || !old_spelling)) {
    return std::string(text);
  }

  const std::string_view newline = text.find("\r\n") != std::string_view::npos ? "\r\n" : "\n";
  std::string merged;
  std::string from_table;  // What stood in [rexnet], for a place above the first table.
  std::set<std::string_view> placed;
  size_t table_at = std::string::npos;
  for (size_t i = 0; i < lines->size(); ++i) {
    const Line& line = (*lines)[i];
    if (i == first_table) {
      table_at = merged.size();
    }
    if (line.rexnet_header) {
      continue;
    }
    if (line.name.empty()) {
      merged += line.text;
      continue;
    }
    const bool is_switch = line.name == "rexnet";
    // The line in the old spelling keeps its place and wins over the other for everything but the switch.
    if ((!line.old_spelling && old_names.contains(line.name)) || !placed.insert(line.name).second) {
      continue;
    }
    std::string stated;
    if (is_switch && SaysOn(line.value) != on) {
      const size_t comment = line.value.find('#');
      stated = "rexnet = " + std::string(on ? "true" : "false") +
               (comment == std::string_view::npos ? std::string(newline)
                                                  : " " + std::string(line.value.substr(comment)));
    } else if (line.old_spelling) {
      stated = line.text;
    } else {
      stated = line.name + " =" + std::string(line.value);
    }
    if (!stated.ends_with('\n')) {
      stated += newline;
    }
    (first_table != std::string_view::npos && i > first_table ? from_table : merged) += stated;
  }
  if (!from_table.empty()) {
    if (table_at == std::string::npos) {
      table_at = merged.size();
    }
    merged.insert(table_at, from_table);
  }
  return merged;
}

ConfigFile PrepareConfigFile(const std::filesystem::path& file, std::string& problem) {
  problem.clear();
  std::error_code error;
  if (file.empty() || std::filesystem::status(file, error).type() == std::filesystem::file_type::not_found) {
    return ConfigFile::kMissing;
  }
  const std::optional<std::string> text = std::filesystem::is_directory(file, error) ? std::nullopt : ReadText(file);
  if (!text) {
    problem = "the file cannot be opened";
    return ConfigFile::kBroken;
  }
  const std::string merged = MergeRexNetSpellings(*text);
  const ConfigFile judged = Judge(merged, problem);
  if (judged == ConfigFile::kBroken) {
    return judged;
  }
  if (merged != *text && !ReplaceText(file, merged)) {
    problem = "it holds both spellings of the RexNet settings and cannot be written";
    return ConfigFile::kBroken;
  }
  return judged;
}

rex::Result<void> KeepRexNetOff(rex::SettingsRegistry& settings) {
  if (!settings.Find(kOnline).has_value()) {
    return {};
  }
  return settings.SetText(rex::SettingLayer::kLock, kOnline, "false");
}

}  // namespace refii::settings
