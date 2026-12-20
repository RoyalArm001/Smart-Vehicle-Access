// Offline comparison helper. Reject unsupported characters instead of dropping them.
#include <cstdio>
#include <string>

int main(int argc, char** argv) {
    if (argc != 2) return 2;
    std::string key;
    for (unsigned char c : std::string(argv[1])) {
        if (c == ' ' || c == '-') continue;
        if (c >= 'a' && c <= 'z') c -= 'a' - 'A';
        if (!(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9')) return 2;
        if (key.size() >= 32) return 2;
        key.push_back(static_cast<char>(c));
    }
    if (key.empty()) return 2;
    return std::puts(key.c_str()) < 0 ? 1 : 0;
}
