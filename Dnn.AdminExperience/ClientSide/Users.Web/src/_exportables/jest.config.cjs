module.exports = {
    testEnvironment: "node",
    transform: {
        "^.+\\.tsx?$": ["@swc/jest", {
            jsc: { parser: { syntax: "typescript", tsx: true }, transform: { react: { runtime: "classic" } } }
        }]
    },
};
