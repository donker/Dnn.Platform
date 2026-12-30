const React = require("react");
const { create, act } = require("react-test-renderer");

jest.mock("localization", () => ({ get: key => key }), { virtual: true });
jest.mock("utils", () => ({ notify: jest.fn() }), { virtual: true });
jest.mock("./style.less", () => ({}));
jest.mock("@dnnsoftware/dnn-react-common", () => ({
    Button: ({ children, disabled, onClick, type }) => React.createElement("button", { disabled, onClick, role: type }, children)
}), { virtual: true });
jest.mock("../../../services", () => ({
    CommonUsersService: {
        getUserProfile: jest.fn(),
        updateUserProfile: jest.fn(),
        uploadProfileImage: jest.fn()
    }
}));

const { CommonUsersService } = require("../../../services");
const utilities = require("utils");
const EditProfile = require("./index").default;

function changeEvent(value, valid = true) {
    return { target: { value }, currentTarget: { validity: { valid } } };
}

function nativeProfile(value = "Original") {
    return {
        requiresLegacy: false,
        fields: [{
            id: 1, name: "FirstName", category: "Name", categoryKey: "Name", label: "First name",
            help: null, value, type: "text", Required: false, Length: 50, ValidationExpression: ""
        }],
        countries: [], regions: [], locales: [], timezones: [], files: [],
        folder: "users/1/", isHostFolder: false, imageExtensions: "png,jpg"
    };
}

beforeEach(() => jest.clearAllMocks());

test("saves only changed values, shows a toast, and closes the panel", () => {
    let tree;
    const collapse = jest.fn();
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1, collapse })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](nativeProfile()); });
    act(() => { tree.root.findByProps({ id: "profile-1-1" }).props.onChange(changeEvent("Changed")); });
    act(() => { tree.root.findByType("form").props.onSubmit({ preventDefault() {} }); });
    expect(CommonUsersService.updateUserProfile.mock.calls[0][0]).toEqual({ userId: 1, values: { 1: "Changed" } });
    act(() => { CommonUsersService.updateUserProfile.mock.calls[0][1](); });
    expect(utilities.notify).toHaveBeenCalledWith("ProfileSaved", 3000);
    expect(collapse).toHaveBeenCalledTimes(1);
});

test("cancel closes the panel without saving", () => {
    let tree;
    const collapse = jest.fn();
    const preventDefault = jest.fn();
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1, collapse })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](nativeProfile()); });
    act(() => { tree.root.findByProps({ role: "neutral" }).props.onClick({ preventDefault }); });
    expect(preventDefault).toHaveBeenCalledTimes(1);
    expect(collapse).toHaveBeenCalledTimes(1);
    expect(CommonUsersService.updateUserProfile).not.toHaveBeenCalled();
});

test("marks required fields and reflects invalid and corrected input", () => {
    const data = nativeProfile("");
    data.fields[0].Required = true;
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1, collapse: jest.fn() })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](data); });
    expect(tree.root.findByProps({ className: "profile-required-help" }).children).toContain("ProfileRequiredFields");
    expect(tree.root.findByProps({ className: "profile-required" }).children).toContain(" *");
    expect(tree.root.findByProps({ id: "profile-1-1" }).props.required).toBe(true);
    act(() => { tree.root.findByProps({ id: "profile-1-1" }).props.onInvalid(); });
    expect(tree.root.findByProps({ id: "profile-1-1" }).props["aria-invalid"]).toBe(true);
    act(() => { tree.root.findByProps({ id: "profile-1-1" }).props.onChange(changeEvent("Valid")); });
    expect(tree.root.findByProps({ id: "profile-1-1" }).props["aria-invalid"]).toBe(false);
    act(() => { tree.root.findByProps({ id: "profile-1-1" }).props.onBlur(changeEvent("", false)); });
    expect(tree.root.findByProps({ id: "profile-1-1" }).props["aria-invalid"]).toBe(true);
});

test("shows all existing invalid fields immediately and updates them as values change", () => {
    const data = nativeProfile("");
    const field = data.fields[0];
    data.fields = [
        { ...field, id: 1, Required: true },
        { ...field, id: 2, Required: false },
        { ...field, id: 3, type: "integer", value: "2147483648" }
    ];
    const controls = [
        { dataset: { profileFieldId: "1" }, validity: { valid: false } },
        { dataset: { profileFieldId: "2" }, validity: { valid: true } },
        { dataset: { profileFieldId: "3" }, validity: { valid: false } }
    ];
    let tree;
    act(() => {
        tree = create(React.createElement(EditProfile, { userId: 1, collapse: jest.fn() }), {
            createNodeMock: element => element.type === "form" ? { querySelectorAll: () => controls } : null
        });
    });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](data); });
    expect(tree.root.findByProps({ id: "profile-1-1" }).props["aria-invalid"]).toBe(true);
    expect(tree.root.findByProps({ id: "profile-1-2" }).props["aria-invalid"]).toBe(false);
    expect(tree.root.findByProps({ id: "profile-1-3" }).props["aria-invalid"]).toBe(true);
    controls[0].validity.valid = true;
    act(() => { tree.root.findByProps({ id: "profile-1-1" }).props.onChange(changeEvent("Valid")); });
    expect(tree.root.findByProps({ id: "profile-1-1" }).props["aria-invalid"]).toBe(false);
    expect(tree.root.findByProps({ id: "profile-1-3" }).props["aria-invalid"]).toBe(true);
});

test("validates blur after the event's current target has been cleared", () => {
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1, collapse: jest.fn() })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](nativeProfile()); });
    const event = changeEvent("", false);
    act(() => {
        const input = tree.root.findByProps({ id: "profile-1-1" });
        input.props.onChange(changeEvent(""));
        input.props.onBlur(event);
        event.currentTarget = {};
    });
    expect(tree.root.findByProps({ id: "profile-1-1" }).props["aria-invalid"]).toBe(true);
});

test("uses the iframe only when the server explicitly requests fallback", () => {
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1 })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1]({ requiresLegacy: true, editProfileUrl: "/legacy" }); });
    expect(tree.root.findByType("iframe").props.src).toBe("/legacy");
});

test("reports an unavailable fallback rather than loading an empty iframe", () => {
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1 })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1]({ requiresLegacy: true, editProfileUrl: "" }); });
    expect(tree.root.findByProps({ role: "alert" }).children).toContain("ProfileLegacyUnavailable");
    expect(tree.root.findAllByType("iframe")).toHaveLength(0);
});

test("shows a failure instead of falling back after a failed request", () => {
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1 })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][2]({ responseJSON: { Message: "Denied" } }); });
    expect(tree.root.findByProps({ role: "alert" }).children).toContain("Denied");
    expect(tree.root.findAllByType("iframe")).toHaveLength(0);
});

test("ignores an earlier user's response after switching users", () => {
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1 })); });
    act(() => { tree.update(React.createElement(EditProfile, { userId: 2 })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[1][1](nativeProfile("Second")); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](nativeProfile("First")); });
    expect(tree.root.findByProps({ id: "profile-2-1" }).props.value).toBe("Second");
});

test("uploads an image to the target user's folder before saving it", () => {
    const data = nativeProfile();
    data.fields = [{ ...data.fields[0], type: "image", value: "", name: "Photo" }];
    const file = { name: "photo.png" };
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1 })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](data); });
    act(() => { tree.root.findByProps({ type: "file" }).props.onChange({ target: { files: [file], value: "photo.png" } }); });
    expect(CommonUsersService.uploadProfileImage.mock.calls[0].slice(0, 4)).toEqual([file, "users/1/", false, "png,jpg"]);
    act(() => { CommonUsersService.uploadProfileImage.mock.calls[0][4]({ FileId: "42", FilePath: "/photo.png" }); });
    act(() => { tree.root.findByType("form").props.onSubmit({ preventDefault() {} }); });
    expect(CommonUsersService.updateUserProfile.mock.calls[0][0].values).toEqual({ 1: "42" });
});

test("reports invalid image upload responses without changing the selected value", () => {
    const data = nativeProfile();
    data.fields = [{ ...data.fields[0], type: "image", value: "", name: "Photo" }];
    let tree;
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1 })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](data); });
    act(() => { tree.root.findByProps({ type: "file" }).props.onChange({ target: { files: [{ name: "photo.png" }], value: "photo.png" } }); });
    act(() => { CommonUsersService.uploadProfileImage.mock.calls[0][4]("invalid"); });
    expect(tree.root.findByProps({ role: "alert" }).children).toContain("ProfileImageUploadError");
    expect(tree.root.findByProps({ id: "profile-1-1" }).props.value).toBe("");
});

test("clears the dependent region when its country changes", () => {
    const data = nativeProfile();
    const field = data.fields[0];
    data.fields = [
        { ...field, id: 2, name: "Country", categoryKey: "Address", type: "country", value: "1" },
        { ...field, id: 3, name: "Region", categoryKey: "Address", type: "region", value: "10", Required: true }
    ];
    data.countries = [{ value: "1", label: "One" }, { value: "2", label: "Two" }];
    data.regions = [{ country: "1", value: "10", label: "First" }, { country: "2", value: "20", label: "Second" }];
    const region = { dataset: { profileFieldId: "3" }, validity: { valid: true } };
    let tree;
    act(() => {
        tree = create(React.createElement(EditProfile, { userId: 1 }), {
            createNodeMock: element => element.type === "form" ? { querySelectorAll: () => [region] } : null
        });
    });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](data); });
    expect(tree.root.findByProps({ id: "profile-1-3" }).props["aria-invalid"]).toBe(false);
    region.validity.valid = false;
    act(() => { tree.root.findByProps({ id: "profile-1-2" }).props.onChange(changeEvent("Two")); });
    expect(tree.root.findByProps({ id: "profile-1-3" }).props.value).toBe("");
    expect(tree.root.findByProps({ id: "profile-1-3" }).props["aria-invalid"]).toBe(true);
    act(() => { tree.root.findByType("form").props.onSubmit({ preventDefault() {} }); });
    expect(CommonUsersService.updateUserProfile.mock.calls[0][0].values).toEqual({ 2: "2", 3: "" });
});

test("keeps edits and shows an error when saving fails", () => {
    let tree;
    const collapse = jest.fn();
    act(() => { tree = create(React.createElement(EditProfile, { userId: 1, collapse })); });
    act(() => { CommonUsersService.getUserProfile.mock.calls[0][1](nativeProfile()); });
    act(() => { tree.root.findByProps({ id: "profile-1-1" }).props.onChange(changeEvent("Changed")); });
    act(() => { tree.root.findByType("form").props.onSubmit({ preventDefault() {} }); });
    act(() => { CommonUsersService.updateUserProfile.mock.calls[0][2]({ responseJSON: { Message: "Save failed" } }); });
    expect(tree.root.findByProps({ role: "alert" }).children).toContain("Save failed");
    expect(tree.root.findByProps({ id: "profile-1-1" }).props.value).toBe("Changed");
    expect(collapse).not.toHaveBeenCalled();
    expect(utilities.notify).not.toHaveBeenCalled();
});
