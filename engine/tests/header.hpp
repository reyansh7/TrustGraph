// Reads tg.h, so the tests compare the library with the contract and not with a second copy of it.
#pragma once

#include <fstream>
#include <regex>
#include <sstream>
#include <string>
#include <vector>

inline std::string header_text() {
  std::ifstream file(TG_HEADER_PATH);
  std::ostringstream text;
  text << file.rdbuf();
  return text.str();
}

// Every match of `pattern` in the header, as its capture groups.
inline std::vector<std::vector<std::string>> header_matches(const std::string& pattern) {
  const std::string text = header_text();
  const std::regex expression(pattern);
  std::vector<std::vector<std::string>> matches;
  for (auto it = std::sregex_iterator(text.begin(), text.end(), expression); it != std::sregex_iterator(); ++it) {
    std::vector<std::string> groups;
    for (std::size_t i = 1; i < it->size(); ++i) groups.push_back((*it)[i].str());
    matches.push_back(groups);
  }
  return matches;
}
